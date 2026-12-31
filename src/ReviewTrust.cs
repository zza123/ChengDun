using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ChengDun {
    // Session-only review markers for verified file versions.
    // This module never reads files, persists state, changes system settings,
    // filters detections or suppresses notices.
    internal sealed class ReviewTrustRecord {
        internal FileReview Evidence;
        public string Path,Hash,Publisher;
        public DateTime VerifiedAt,GrantedAt,ExpiresAt;
        public TimeSpan Duration;
    }

    internal sealed class ReviewTrustNotice {
        public string Path,Reason,Text;
        public DateTime At;
    }

    internal sealed class ReviewTrustStore {
        internal static readonly TimeSpan[] Durations=new[]{TimeSpan.FromHours(1),TimeSpan.FromHours(8),TimeSpan.FromHours(24)};
        internal static readonly string[] DurationLabels=new[]{"1 小时","8 小时","24 小时"};
        internal static readonly TimeSpan MaximumDuration=TimeSpan.FromHours(24);
        readonly Dictionary<string,ReviewTrustRecord> records=new Dictionary<string,ReviewTrustRecord>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,ReviewTrustNotice> notices=new Dictionary<string,ReviewTrustNotice>(StringComparer.OrdinalIgnoreCase);
        DateTime? highWater;
        ReviewTrustNotice globalNotice;
        bool clockBehind;

        internal int ActiveCount { get { return records.Count; } }
        internal bool ClockBehind { get { return clockBehind; } }
        internal ReviewTrustNotice GlobalNotice { get { return globalNotice; } }

        internal static string CleanPublisher(string publisher) {
            return publisher==null?null:publisher.Trim();
        }
        internal static string CleanHash(string hash) {
            return hash==null?null:hash.Trim().ToUpperInvariant();
        }
        internal static bool IsSha256(string hash) {
            if(hash==null) return false;
            string text=hash.Trim();
            if(text.Length!=64) return false;
            for(int i=0;i<text.Length;i++) {
                char c=text[i];
                if(!((c>='0' && c<='9') || (c>='a' && c<='f') || (c>='A' && c<='F'))) return false;
            }
            return true;
        }
        internal static string IneligibleReason(FileReview review) {
            if(review==null) return "尚未选择核验文件。";
            if(!review.Verified) return "当前文件未通过签名核验。";
            if(string.IsNullOrWhiteSpace(review.Publisher)) return "当前核验未取得发布者。";
            if(string.IsNullOrWhiteSpace(review.File) || !Signature.LocalPath(review.File)) return "当前结果缺少完整文件路径。";
            if(!IsSha256(review.Hash)) return "当前结果缺少有效的 SHA-256 摘要。";
            return null;
        }
        internal static bool CanTrust(FileReview review) {
            return IneligibleReason(review)==null;
        }
        internal static bool IsPending(FileReview review) {
            return review!=null && !review.Verified && string.IsNullOrEmpty(review.Hash) && review.Checked==default(DateTime) &&
                !string.IsNullOrEmpty(review.Status) && review.Status.IndexOf("正在",StringComparison.Ordinal)>=0;
        }
        internal static bool SameReview(FileReview a,FileReview b) {
            if(IneligibleReason(a)!=null || IneligibleReason(b)!=null) return false;
            return string.Equals(a.File,b.File,StringComparison.OrdinalIgnoreCase) &&
                string.Equals(CleanHash(a.Hash),CleanHash(b.Hash),StringComparison.OrdinalIgnoreCase) &&
                string.Equals(CleanPublisher(a.Publisher),CleanPublisher(b.Publisher),StringComparison.Ordinal);
        }
        static bool SameIdentity(FileReview review,ReviewTrustRecord record) {
            if(IneligibleReason(review)!=null || record==null) return false;
            return string.Equals(review.File,record.Path,StringComparison.OrdinalIgnoreCase) &&
                string.Equals(CleanHash(review.Hash),record.Hash,StringComparison.OrdinalIgnoreCase) &&
                string.Equals(CleanPublisher(review.Publisher),record.Publisher,StringComparison.Ordinal);
        }

        internal void Observe(FileReview current,DateTime now) {
            if(highWater.HasValue && now<highWater.Value) {
                clockBehind=true;
                InvalidateForRollback(now);
                return;
            }
            clockBehind=false;
            highWater=now;
            PruneExpired(now);
            if(current==null || IsPending(current) || string.IsNullOrWhiteSpace(current.File)) return;
            ReviewTrustRecord record;
            if(!records.TryGetValue(current.File,out record)) return;
            if(SameIdentity(current,record)) {
                record.Evidence=current;
                notices.Remove(record.Path);
                return;
            }
            string reason,text;
            if(IsSha256(current.Hash) && !string.Equals(CleanHash(current.Hash),record.Hash,StringComparison.OrdinalIgnoreCase)) {
                reason="changed";
                text="旧版本标记已失效　重新核验发现文件摘要已变化。只标记核验时的版本，当前文件需要重新确认。";
            } else if(!current.Verified) {
                reason="unverified";
                text="旧版本标记已失效　本次重新核验未通过或未完成，无法确认当前文件。请重新核验后再确认。";
            } else if(!IsSha256(current.Hash)) {
                reason="incomplete";
                text="旧版本标记已失效　本次重新核验缺少有效的 SHA-256 摘要，无法确认当前文件。请重新核验后再确认。";
            } else if(!string.Equals(CleanPublisher(current.Publisher),record.Publisher,StringComparison.Ordinal)) {
                reason="publisher";
                text="旧版本标记已失效　重新核验的发布者与标记时不一致。请重新核验当前文件。";
            } else {
                reason="identity";
                text="旧版本标记已失效　当前文件身份与标记时不一致。请重新核验当前文件。";
            }
            records.Remove(record.Path);
            Remember(record.Path,reason,text,now);
        }

        readonly System.Runtime.CompilerServices.ConditionalWeakTable<FileReview,object> expiredEvidence=
            new System.Runtime.CompilerServices.ConditionalWeakTable<FileReview,object>();
        internal bool RequiresReview(FileReview review) {
            object value;
            return review!=null && expiredEvidence.TryGetValue(review,out value);
        }
        internal bool Revoke(ReviewTrustRecord item) {
            return item!=null && RecordFor(item.Path)==item && records.Remove(item.Path);
        }
        internal bool Grant(FileReview review,TimeSpan duration,DateTime now) {
            if(highWater.HasValue && now<highWater.Value) {
                clockBehind=true;
                InvalidateForRollback(now);
                return false;
            }
            if(IneligibleReason(review)!=null || duration<=TimeSpan.Zero || duration>MaximumDuration) return false;
            clockBehind=false;
            highWater=now;
            PruneExpired(now);
            if(RequiresReview(review))return false;
            string path=review.File;
            if(records.Count>=128 && !records.ContainsKey(path))return false;
            var record=new ReviewTrustRecord {
                Path=path,
                Hash=CleanHash(review.Hash),
                Publisher=CleanPublisher(review.Publisher),
                Evidence=review,VerifiedAt=review.Checked,
                GrantedAt=now,
                ExpiresAt=now.Add(duration),
                Duration=duration
            };
            records[path]=record;
            notices.Remove(path);
            globalNotice=null;
            return true;
        }

        internal int RevokeAll(DateTime now) {
            if(highWater.HasValue && now<highWater.Value) {
                clockBehind=true;
                InvalidateForRollback(now);
                return 0;
            }
            clockBehind=false;
            if(!highWater.HasValue || now>highWater.Value) highWater=now;
            PruneExpired(now);
            int count=records.Count;
            if(count<=0) return 0;
            records.Clear();
            notices.Clear();
            globalNotice=new ReviewTrustNotice {
                Path=null,Reason="revoked",At=now,
                Text="已全部撤销本次会话的 "+count+" 个信任标记。"
            };
            return count;
        }

        internal ReviewTrustRecord Match(FileReview review) {
            if(IneligibleReason(review)!=null) return null;
            ReviewTrustRecord record;
            if(!records.TryGetValue(review.File,out record)) return null;
            return SameIdentity(review,record)?record:null;
        }
        internal ReviewTrustRecord RecordFor(string path) {
            if(string.IsNullOrWhiteSpace(path)) return null;
            ReviewTrustRecord record;
            return records.TryGetValue(path,out record)?record:null;
        }
        internal ReviewTrustNotice NoticeFor(string path) {
            if(string.IsNullOrWhiteSpace(path)) return null;
            ReviewTrustNotice notice;
            return notices.TryGetValue(path,out notice)?notice:null;
        }
        internal ReviewTrustRecord[] Snapshot() {
            var list=new List<ReviewTrustRecord>(records.Values);
            list.Sort(delegate(ReviewTrustRecord a,ReviewTrustRecord b) {
                return StringComparer.OrdinalIgnoreCase.Compare(a.Path,b.Path);
            });
            return list.ToArray();
        }

        void PruneExpired(DateTime now) {
            List<string> expired=null;
            foreach(var pair in records) {
                if(now>=pair.Value.ExpiresAt) {
                    if(expired==null) expired=new List<string>();
                    expired.Add(pair.Key);
                }
            }
            if(expired==null) return;
            foreach(string key in expired) {
                ReviewTrustRecord record;
                if(!records.TryGetValue(key,out record)) continue;
                expiredEvidence.GetOrCreateValue(record.Evidence);
                records.Remove(key);
                Remember(record.Path,"expired",
                    "此文件的信任已到期（"+ReviewTrustText.Expires(record.ExpiresAt)+"）。只标记核验时的版本，重新核验并手动确认后才能确认当前文件。",now);
            }
        }
        void InvalidateForRollback(DateTime now) {
            int removed=records.Count;
            records.Clear();
            notices.Clear();
            globalNotice=new ReviewTrustNotice {
                Path=null,Reason="rollback",At=now,
                Text=removed>0?
                    "检测到系统时钟回退，本次会话的 "+removed+" 个信任标记已全部失效。请核对系统时间。重新核验并手动确认后才能再次标记当前文件。":
                    "检测到系统时钟回退，无法安全计算信任期限。请核对系统时间。重新核验并手动确认后才能标记当前文件。"
            };
        }
        void Remember(string path,string reason,string text,DateTime at) {
            if(notices.Count>=128 && !notices.ContainsKey(path)) {
                string oldestKey=null;
                DateTime oldest=DateTime.MaxValue;
                foreach(var pair in notices) {
                    if(oldestKey==null || pair.Value.At<oldest) {
                        oldestKey=pair.Key;
                        oldest=pair.Value.At;
                    }
                }
                if(oldestKey!=null) notices.Remove(oldestKey);
            }
            notices[path]=new ReviewTrustNotice {Path=path,Reason=reason,Text=text,At=at};
        }
    }

    internal static class ReviewTrustText {
        internal const string ScopeHint="仅本次会话有效，只标记核验时的版本。不会自动读取文件，重新核验才能确认当前文件。标记不会影响检测，也不会放行程序或压制任何提醒。";
        internal static string DurationLabel(TimeSpan duration) {
            if(duration==TimeSpan.FromHours(1)) return "1 小时";
            if(duration==TimeSpan.FromHours(8)) return "8 小时";
            if(duration==TimeSpan.FromHours(24)) return "24 小时";
            if(duration.TotalHours>=1 && duration.TotalHours==Math.Floor(duration.TotalHours))
                return ((int)duration.TotalHours)+" 小时";
            if(duration.TotalMinutes>=1 && duration.TotalMinutes==Math.Floor(duration.TotalMinutes))
                return ((int)duration.TotalMinutes)+" 分钟";
            return Math.Max(1,(int)Math.Ceiling(duration.TotalSeconds))+" 秒";
        }
        internal static string Remaining(TimeSpan left) {
            if(left<=TimeSpan.Zero) return "已到期";
            if(left.TotalHours>=1) {
                int hours=(int)Math.Floor(left.TotalHours);
                int minutes=(int)Math.Floor(left.Subtract(TimeSpan.FromHours(hours)).TotalMinutes);
                return hours+" 小时 "+minutes+" 分钟";
            }
            if(left.TotalMinutes>=1) return Math.Max(1,(int)Math.Ceiling(left.TotalMinutes))+" 分钟";
            return Math.Max(1,(int)Math.Ceiling(left.TotalSeconds))+" 秒";
        }
        internal static string Expires(DateTime at) {
            return at.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        }
        internal static string Confirm(string path,string publisher,string hash,TimeSpan duration) {
            return "仅标记此次核验通过的版本，不表示当前磁盘文件始终相同。\n\n"+
                "文件位置　"+path+"\n"+
                "签名发布者　"+publisher+"\n"+
                "SHA-256　"+hash+"\n"+
                "有效期限　"+DurationLabel(duration)+"（仅本次会话，退出后自动清除）\n\n"+
                "只记录此版本。不会自动复查文件，不会影响检测、放行程序或压制任何提醒。\n"+
                "文件摘要变化、标记到期、系统时钟回退或全部撤销后，标记即失效。重新核验才能确认当前文件。\n\n"+
                "确认标记这个核验版本吗？";
        }
    }

    public sealed partial class Shell {
        bool reviewTrustReady;
        readonly ReviewTrustStore reviewTrustStore=new ReviewTrustStore();
        Border reviewTrustCard;
        TextBlock reviewTrustState,reviewTrustSummary,reviewTrustHint;
        ComboBox reviewTrustDuration;
        Button reviewTrustGrant,reviewTrustRevoke;

        internal void InitReviewTrust() {
            if(reviewTrustReady || disposed) return;
            StackPanel host=Get<StackPanel>("TrustHost");
            if(host==null) return;
            Style tile=Window.TryFindResource("Tile") as Style;
            Style hint=Window.TryFindResource("Hint") as Style;
            Style h2=Window.TryFindResource("H2") as Style;
            Style secondary=Window.TryFindResource("Secondary") as Style;

            reviewTrustCard=new Border {Margin=new Thickness(0,14,0,0),Padding=new Thickness(16,12,16,12)};
            if(tile!=null) reviewTrustCard.Style=tile;
            else {
                reviewTrustCard.Background=Brushes.White;
                reviewTrustCard.BorderBrush=new SolidColorBrush(Color.FromRgb(0xDF,0xE7,0xF0));
                reviewTrustCard.BorderThickness=new Thickness(1);
                reviewTrustCard.CornerRadius=new CornerRadius(12);
            }

            var title=new TextBlock {Text="限期信任（仅本次会话）",FontWeight=FontWeights.Bold,FontSize=17};
            if(h2!=null) title.Style=h2;
            reviewTrustState=new TextBlock {TextWrapping=TextWrapping.Wrap,LineHeight=22,Margin=new Thickness(0,6,0,8)};

            var row=new WrapPanel {Margin=new Thickness(0,0,0,2)};
            var label=new TextBlock {
                Text="有效期限",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,8),
                Foreground=new SolidColorBrush(Color.FromRgb(0x54,0x6B,0x81))
            };
            reviewTrustDuration=new ComboBox {
                Width=96,Padding=new Thickness(8,5,8,5),Margin=new Thickness(0,0,8,8),
                VerticalAlignment=VerticalAlignment.Center,ToolTip="选择限期信任的时长（仅本次会话）。"
            };
            System.Windows.Automation.AutomationProperties.SetName(reviewTrustDuration,"信任期限");
            reviewTrustDuration.ItemsSource=ReviewTrustStore.DurationLabels;
            reviewTrustDuration.SelectedIndex=0;
            reviewTrustGrant=new Button {
                Content="确认信任 1 小时",Padding=new Thickness(14,7,14,7),Margin=new Thickness(0,0,8,8),
                VerticalAlignment=VerticalAlignment.Center,ToolTip="需要手动确认。只标记当前核验通过的版本。"
            };
            reviewTrustRevoke=new Button {
                Content="全部撤销",Padding=new Thickness(14,7,14,7),Margin=new Thickness(0,0,0,8),
                VerticalAlignment=VerticalAlignment.Center,ToolTip="立即撤销本次会话中的全部信任标记。"
            };
            if(secondary!=null) reviewTrustRevoke.Style=secondary;
            ToolTipService.SetShowOnDisabled(reviewTrustRevoke,true);
            row.Children.Add(label);
            row.Children.Add(reviewTrustDuration);
            row.Children.Add(reviewTrustGrant);
            row.Children.Add(reviewTrustRevoke);

            reviewTrustSummary=new TextBlock {Margin=new Thickness(0,2,0,5),FontSize=13,TextWrapping=TextWrapping.Wrap};
            if(hint!=null) reviewTrustSummary.Style=hint;
            reviewTrustHint=new TextBlock {Text=ReviewTrustText.ScopeHint,TextWrapping=TextWrapping.Wrap};
            if(hint!=null) reviewTrustHint.Style=hint;

            var stack=new StackPanel();
            stack.Children.Add(title);
            stack.Children.Add(reviewTrustState);
            stack.Children.Add(row);
            stack.Children.Add(reviewTrustSummary);
            var manage=new Button{Content="查看与逐项撤销",HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,6,0,4)};
            manage.Click+=(sender,args)=>{
                RefreshReviewTrust();
                var menu=new ContextMenu{PlacementTarget=manage};
                foreach(var item in reviewTrustStore.Snapshot()){
                    var selected=item;
                    var entry=new MenuItem{Header="撤销　"+item.Path+"　·　"+item.Publisher+"　至 "+ReviewTrustText.Expires(item.ExpiresAt),
                        ToolTip="核验时间　"+item.VerifiedAt.ToString("g")+"\nSHA-256　"+item.Hash};
                    entry.Click+=(o,e)=>{reviewTrustStore.Revoke(selected);RefreshReviewTrust();};
                    menu.Items.Add(entry);
                }
                if(menu.Items.Count==0)menu.Items.Add(new MenuItem{Header="暂无有效标记",IsEnabled=false});
                menu.IsOpen=true;
            };
            stack.Children.Add(manage);
            stack.Children.Add(reviewTrustHint);
            reviewTrustCard.Child=stack;

            reviewTrustGrant.Click+=(s,e)=>GrantReviewTrust();
            reviewTrustRevoke.Click+=(s,e)=>RevokeAllReviewTrust();
            reviewTrustDuration.SelectionChanged+=(s,e)=>{if(reviewTrustReady) RefreshReviewTrust();};

            host.Children.Add(reviewTrustCard);
            reviewTrustReady=true;
            RegisterReviewTrustName("ReviewTrustCard",reviewTrustCard);
            RegisterReviewTrustName("ReviewTrustState",reviewTrustState);
            RegisterReviewTrustName("ReviewTrustSummary",reviewTrustSummary);
            RegisterReviewTrustName("ReviewTrustDuration",reviewTrustDuration);
            RegisterReviewTrustName("ReviewTrustGrant",reviewTrustGrant);
            RegisterReviewTrustName("ReviewTrustRevoke",reviewTrustRevoke);
            RegisterReviewTrustName("ReviewTrustHint",reviewTrustHint);
            RefreshReviewTrust();
        }

        void RegisterReviewTrustName(string name,object element) {
            if(Window.FindName(name)==null) Window.RegisterName(name,element);
        }

        internal void RefreshReviewTrust() {
            if(!reviewTrustReady || disposed) return;
            DateTime now=DateTime.UtcNow;
            reviewTrustStore.Observe(reviewed,now);
            bool eligible=ReviewTrustStore.CanTrust(reviewed);
            bool pending=ReviewTrustStore.IsPending(reviewed);
            ReviewTrustRecord record=eligible?reviewTrustStore.Match(reviewed):null;
            ReviewTrustNotice notice=null;
            if(reviewed!=null && !string.IsNullOrWhiteSpace(reviewed.File)) notice=reviewTrustStore.NoticeFor(reviewed.File);
            if(notice==null && record==null) notice=reviewTrustStore.GlobalNotice;

            string text;
            Brush color=Window.Foreground;
            if(reviewTrustStore.ClockBehind && record==null && reviewTrustStore.GlobalNotice!=null) {
                text=reviewTrustStore.GlobalNotice.Text;
                color=Brushes.SaddleBrown;
            } else if(record!=null) {
                text="已限期信任当前核验版本，至 "+ReviewTrustText.Expires(record.ExpiresAt)+"（剩余 "+
                    ReviewTrustText.Remaining(record.ExpiresAt-now)+"）。只标记核验时的版本，不表示当前磁盘文件仍然相同。重新核验才能确认当前文件。";
                color=Brushes.Teal;
            } else if(pending) {
                text="正在重新核验当前文件。核验完成前不确认当前磁盘文件。已有标记只针对上次核验的版本。";
            } else if(notice!=null && notice.Reason=="expired" && eligible && !reviewTrustStore.RequiresReview(reviewed)) {
                text="已重新核验，请核对版本后手动确认。";
            } else if(notice!=null && notice.Path!=null) {
                text=notice.Text;
                color=Brushes.SaddleBrown;
            } else if(reviewed!=null && !eligible) {
                text="当前文件不符合标记条件　"+ReviewTrustStore.IneligibleReason(reviewed)+
                    "只有核验通过、带发布者、完整路径和 SHA-256 的文件版本才能限时标记。";
                color=Brushes.SaddleBrown;
            } else if(notice!=null) {
                text=notice.Text;
            } else if(reviewed==null) {
                text="尚未核验文件。只有核验通过、带发布者、完整路径和 SHA-256 的文件版本才能限时标记。";
            } else {
                text="当前核验版本尚未标记。只标记核验时的版本，不表示当前磁盘文件仍然相同。重新核验才能确认当前文件。";
            }
            reviewTrustState.Text=text;
            reviewTrustState.Foreground=color;

            int count=reviewTrustStore.ActiveCount;
            reviewTrustSummary.Text=count==0?
                "本次会话没有有效的信任标记。":
                "本次会话已标记 "+count+" 个文件版本。仅标记核验时的版本，退出后自动清除。";
            int index=reviewTrustDuration.SelectedIndex;
            if(index<0 || index>=ReviewTrustStore.Durations.Length) index=0;
            reviewTrustGrant.Content="确认信任 "+ReviewTrustStore.DurationLabels[index];
            bool full=count>=128 && record==null;
            if(full)reviewTrustSummary.Text="已达到 128 个标记上限。请先撤销或等待到期。";
            bool interactive=eligible && !reviewTrustStore.RequiresReview(reviewed) && !pending && !reviewTrustStore.ClockBehind && !full;
            reviewTrustGrant.IsEnabled=interactive;
            reviewTrustDuration.IsEnabled=interactive;
            reviewTrustRevoke.IsEnabled=count>0;
            if(count==0) {
                reviewTrustRevoke.ToolTip="当前没有可撤销的信任标记。";
            } else {
                ReviewTrustRecord[] active=reviewTrustStore.Snapshot();
                var lines=new string[active.Length];
                for(int i=0;i<active.Length;i++)
                    lines[i]=active[i].Path+"　至 "+ReviewTrustText.Expires(active[i].ExpiresAt);
                reviewTrustRevoke.ToolTip="立即撤销本次会话全部 "+count+" 个信任标记（不改变检测、提醒或系统设置）　\n"+
                    string.Join("\n",lines);
            }
        }

        void GrantReviewTrust() {
            if(!reviewTrustReady || disposed) return;
            FileReview current=reviewed;
            if(reviewTrustStore.RequiresReview(current) || ReviewTrustStore.IsPending(current) || ReviewTrustStore.IneligibleReason(current)!=null) {
                RefreshReviewTrust();
                return;
            }
            int index=reviewTrustDuration.SelectedIndex;
            if(index<0 || index>=ReviewTrustStore.Durations.Length) index=0;
            TimeSpan duration=ReviewTrustStore.Durations[index];
            string text=ReviewTrustText.Confirm(current.File,ReviewTrustStore.CleanPublisher(current.Publisher),
                ReviewTrustStore.CleanHash(current.Hash),duration);
            if(!Confirm("限期信任此文件版本",text)) return;
            FileReview after=reviewed;
            if(!ReviewTrustStore.SameReview(current,after)) {
                RefreshReviewTrust();
                return;
            }
            reviewTrustStore.Grant(after,duration,DateTime.UtcNow);
            RefreshReviewTrust();
        }

        void RevokeAllReviewTrust() {
            if(!reviewTrustReady || disposed) return;
            reviewTrustStore.RevokeAll(DateTime.UtcNow);
            RefreshReviewTrust();
        }
    }
}
