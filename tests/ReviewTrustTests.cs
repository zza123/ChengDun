using System;
using System.Windows;
using System.Windows.Controls;

namespace ChengDun {
    internal static class ReviewTrustTests {
        const string PathA=@"C:\Examples\Office\sync.exe";
        const string PathB=@"C:\Examples\Personal\sync.exe";
        const string Publisher="示例软件工作室";

        static string Digest(char c) {
            return new string(c,64);
        }
        static FileReview Review(string path,char hash,bool verified,string publisher,DateTime at) {
            return new FileReview {
                File=path,Hash=Digest(hash),Publisher=publisher,Checked=at,Verified=verified,
                Status=verified?"嵌入签名通过核验":"未能确认签名",
                Note=verified?"模拟核验通过。":"模拟核验未通过。"
            };
        }

        internal static void Run(Action<bool,string> ok) {
            if(ok==null) throw new ArgumentNullException("ok");
            DateTime t0=new DateTime(2026,3,1,10,0,0);
            var valid=Review(PathA,'A',true,Publisher,t0);

            ok(ReviewTrustStore.CanTrust(valid) && ReviewTrustStore.IneligibleReason(valid)==null,
                "review trust accepts verified signature with publisher, full path and SHA-256");
            ok(!ReviewTrustStore.CanTrust(Review(PathA,'A',false,Publisher,t0)),
                "review trust rejects unverified signature");
            ok(!ReviewTrustStore.CanTrust(Review(PathA,'A',true,"   ",t0)),
                "review trust requires a publisher");
            ok(!ReviewTrustStore.CanTrust(Review("sync.exe",'A',true,Publisher,t0)) &&
               !ReviewTrustStore.CanTrust(Review(@"C:sync.exe",'A',true,Publisher,t0)) &&
               !ReviewTrustStore.CanTrust(Review(@"\\server\share\sync.exe",'A',true,Publisher,t0)),
                "review trust requires a full local path, not a name, relative path or UNC share");
            var badHash=new FileReview {File=PathA,Publisher=Publisher,Checked=t0,Verified=true,Hash="ABC"};
            var noHash=new FileReview {File=PathA,Publisher=Publisher,Checked=t0,Verified=true};
            ok(!ReviewTrustStore.CanTrust(badHash) && !ReviewTrustStore.CanTrust(noHash),
                "review trust requires a 64-character hex SHA-256 digest");

            bool hasHour=false,bounded=true;
            for(int i=0;i<ReviewTrustStore.Durations.Length;i++) {
                if(ReviewTrustStore.Durations[i]==TimeSpan.FromHours(1) && ReviewTrustStore.DurationLabels[i]=="1 小时")
                    hasHour=true;
                if(ReviewTrustStore.Durations[i]<=TimeSpan.Zero ||
                   ReviewTrustStore.Durations[i]>ReviewTrustStore.MaximumDuration) bounded=false;
            }
            ok(hasHour && bounded && ReviewTrustStore.Durations.Length>=1,
                "review trust offers a one-hour option and every duration is bounded");

            var auto=new ReviewTrustStore();
            auto.Observe(valid,t0);
            ok(auto.ActiveCount==0 && auto.Match(valid)==null,
                "observing a verified file never grants trust automatically");

            var store=new ReviewTrustStore();
            string ghost=@"C:\Examples\Missing\ghost.exe";
            var ghostReview=Review(ghost,'D',true,Publisher,t0);
            ok(store.Grant(ghostReview,TimeSpan.FromHours(1),t0) && store.ActiveCount==1 &&
               store.RecordFor(ghost).ExpiresAt==t0.AddHours(1) &&
               store.RecordFor(ghost).Hash==Digest('D'),
                "grant records a one-hour version marker without reading the file");

            var limits=new ReviewTrustStore();
            ok(!limits.Grant(valid,TimeSpan.Zero,t0) &&
               !limits.Grant(valid,TimeSpan.FromHours(-1),t0) &&
               !limits.Grant(valid,ReviewTrustStore.MaximumDuration.Add(TimeSpan.FromMinutes(1)),t0) &&
               limits.ActiveCount==0,
                "grant rejects non-positive or unbounded durations");

            // Same filename in different directories must remain separate identities.
            var paths=new ReviewTrustStore();
            bool grantedA=paths.Grant(valid,TimeSpan.FromHours(1),t0);
            var second=Review(PathB,'A',true,Publisher,t0);
            paths.Observe(second,t0.AddMinutes(5));
            ok(grantedA && paths.Match(valid)!=null && paths.Match(second)==null && paths.ActiveCount==1,
                "same filename in another directory is not covered by the first path's trust");
            ok(paths.Grant(second,TimeSpan.FromHours(1),t0.AddMinutes(5)) &&
               paths.ActiveCount==2 && paths.Match(valid)!=null && paths.Match(second)!=null,
                "same-name paths keep independent trust records");
            var samePathOtherCase=Review(PathA.ToUpperInvariant(),'A',true,Publisher,t0);
            paths.Observe(samePathOtherCase,t0.AddMinutes(6));
            ok(paths.Match(samePathOtherCase)!=null && paths.ActiveCount==2,
                "path match is case-insensitive and does not duplicate a version");

            var expiry=new ReviewTrustStore();
            ok(expiry.Grant(valid,TimeSpan.FromHours(1),t0) && expiry.RecordFor(PathA).ExpiresAt==t0.AddHours(1),
                "one-hour grant stores a finite expiry");
            expiry.Observe(valid,t0.AddMinutes(59));
            ok(expiry.ActiveCount==1 && expiry.Match(valid)!=null,
                "trust stays active before the one-hour boundary");
            expiry.Observe(valid,t0.AddHours(1));
            ReviewTrustNotice expired=expiry.NoticeFor(PathA);
            ok(!expiry.Grant(valid,TimeSpan.FromHours(1),t0.AddHours(2)),"expired evidence cannot be used again");
            var single=new ReviewTrustStore();
            single.Grant(valid,TimeSpan.FromHours(1),t0);
            single.Grant(second,TimeSpan.FromHours(1),t0);
            ok(single.Revoke(single.RecordFor(PathA)) && single.ActiveCount==1 && single.Match(second)!=null,"individual revocation preserves other paths");
            ok(expiry.ActiveCount==0 && expiry.Match(valid)==null && expired!=null &&
               expired.Reason=="expired" && expired.Text.IndexOf("到期",StringComparison.Ordinal)>=0,
                "trust expires at the one-hour boundary");

            var clock=new ReviewTrustStore();
            clock.Grant(valid,TimeSpan.FromHours(1),t0);
            clock.Observe(valid,t0.AddMinutes(10));
            clock.Observe(valid,t0.AddMinutes(5));
            ReviewTrustNotice rollback=clock.GlobalNotice;
            ok(clock.ActiveCount==0 && clock.Match(valid)==null && clock.ClockBehind &&
               rollback!=null && rollback.Reason=="rollback" &&
               rollback.Text.IndexOf("时钟回退",StringComparison.Ordinal)>=0,
                "clock rollback invalidates active session trust and reports it");
            ok(!clock.Grant(valid,TimeSpan.FromHours(1),t0.AddMinutes(6)) && clock.ActiveCount==0,
                "clock rollback blocks new trust while the clock stays behind");
            clock.Observe(valid,t0.AddMinutes(10));
            ok(!clock.ClockBehind && clock.ActiveCount==0,
                "clock catch-up does not revive invalidated trust");
            ok(clock.Grant(valid,TimeSpan.FromHours(1),t0.AddMinutes(10)) && clock.ActiveCount==1 &&
               clock.GlobalNotice==null,
                "a new explicit grant works only after re-observation once the clock catches up");

            var changes=new ReviewTrustStore();
            changes.Grant(valid,TimeSpan.FromHours(1),t0);
            changes.Observe(valid,t0.AddMinutes(1));
            ok(changes.ActiveCount==1 && changes.Match(valid)!=null,
                "identical re-verification keeps session trust");
            var changed=Review(PathA,'B',true,Publisher,t0.AddMinutes(2));
            changes.Observe(changed,t0.AddMinutes(2));
            ReviewTrustNotice changedNotice=changes.NoticeFor(PathA);
            ok(changes.ActiveCount==0 && changes.Match(changed)==null && changes.Match(valid)==null &&
               changedNotice!=null && changedNotice.Reason=="changed" &&
               changedNotice.Text.IndexOf("摘要已变化",StringComparison.Ordinal)>=0,
                "re-verification with a changed digest invalidates the marked version");
            changes.Observe(valid,t0.AddMinutes(3));
            ok(changes.ActiveCount==0 && changes.Match(valid)==null,
                "re-verifying the old digest does not silently restore invalidated trust");

            var pendingReview=new FileReview {
                File=PathA,Status="正在读取签名和文件摘要…",Note="正在核对当前磁盘文件，请稍候。"
            };
            var pendingStore=new ReviewTrustStore();
            pendingStore.Grant(valid,TimeSpan.FromHours(1),t0);
            pendingStore.Observe(pendingReview,t0.AddMinutes(1));
            ok(ReviewTrustStore.IsPending(pendingReview) && pendingStore.ActiveCount==1 &&
               pendingStore.NoticeFor(PathA)==null,
                "in-progress re-verification does not silently erase an existing version marker");

            var failed=Review(PathA,'A',false,null,t0.AddMinutes(2));
            var failedStore=new ReviewTrustStore();
            failedStore.Grant(valid,TimeSpan.FromHours(1),t0);
            failedStore.Observe(failed,t0.AddMinutes(2));
            ok(failedStore.ActiveCount==0 && failedStore.Match(valid)==null &&
               failedStore.NoticeFor(PathA)!=null && failedStore.NoticeFor(PathA).Reason=="unverified",
                "failed re-verification invalidates the previous marker");

            var otherPublisher=Review(PathA,'A',true,"另一发布者",t0.AddMinutes(2));
            var publisherStore=new ReviewTrustStore();
            publisherStore.Grant(valid,TimeSpan.FromHours(1),t0);
            publisherStore.Observe(otherPublisher,t0.AddMinutes(2));
            ok(publisherStore.ActiveCount==0 &&
               publisherStore.NoticeFor(PathA)!=null && publisherStore.NoticeFor(PathA).Reason=="publisher",
                "re-verification with a different publisher invalidates the previous marker");

            var revoke=new ReviewTrustStore();
            revoke.Grant(valid,TimeSpan.FromHours(1),t0);
            revoke.Grant(second,TimeSpan.FromHours(8),t0);
            int removed=revoke.RevokeAll(t0.AddMinutes(1));
            ok(removed==2 && revoke.ActiveCount==0 && revoke.Match(valid)==null && revoke.Match(second)==null &&
               revoke.GlobalNotice!=null && revoke.GlobalNotice.Reason=="revoked",
                "revoke all clears every file version in the session");
            ok(revoke.Grant(valid,TimeSpan.FromHours(1),t0.AddMinutes(2)) && revoke.ActiveCount==1,
                "trust can be granted again only through a new explicit grant after revocation");

            var fresh=new ReviewTrustStore();
            ok(fresh.ActiveCount==0 && fresh.Match(valid)==null && fresh.GlobalNotice==null,
                "trust state is held in memory per session and is not inherited");

            string hint=ReviewTrustText.ScopeHint;
            ok(hint.IndexOf("仅本次会话",StringComparison.Ordinal)>=0 &&
               hint.IndexOf("只标记核验时的版本",StringComparison.Ordinal)>=0 &&
               hint.IndexOf("重新核验才能确认当前文件",StringComparison.Ordinal)>=0 &&
               hint.IndexOf("不会自动读取",StringComparison.Ordinal)>=0 &&
               hint.IndexOf("不会影响检测",StringComparison.Ordinal)>=0 &&
               hint.IndexOf("压制任何提醒",StringComparison.Ordinal)>=0,
                "review trust copy explains session scope, version limit, no reads and no alert suppression");
            string confirm=ReviewTrustText.Confirm(PathA,Publisher,Digest('A'),TimeSpan.FromHours(1));
            ok(confirm.IndexOf(PathA,StringComparison.Ordinal)>=0 &&
               confirm.IndexOf(Publisher,StringComparison.Ordinal)>=0 &&
               confirm.IndexOf(Digest('A'),StringComparison.Ordinal)>=0 &&
               confirm.IndexOf("1 小时",StringComparison.Ordinal)>=0 &&
               confirm.IndexOf("仅本次会话",StringComparison.Ordinal)>=0 &&
               confirm.IndexOf("重新核验才能确认当前文件",StringComparison.Ordinal)>=0 &&
               confirm.IndexOf("不会影响检测",StringComparison.Ordinal)>=0,
                "confirmation copy shows version identity, one-hour period and limits");

            using(var shell=new Shell()) {
                bool safe=true;
                try {
                    shell.RefreshReviewTrust();
                    shell.InitReviewTrust();
                    shell.RefreshReviewTrust();
                } catch(Exception) { safe=false; }
                ok(safe,"review trust refresh is safe before and after optional card initialization");
                StackPanel host=shell.Window.FindName("TrustHost") as StackPanel;
                if(host!=null) RunCard(shell,host,ok);
            }
        }

        static void RunCard(Shell shell,StackPanel host,Action<bool,string> ok) {
            Border card=shell.Window.FindName("ReviewTrustCard") as Border;
            TextBlock state=shell.Window.FindName("ReviewTrustState") as TextBlock;
            ComboBox duration=shell.Window.FindName("ReviewTrustDuration") as ComboBox;
            Button grant=shell.Window.FindName("ReviewTrustGrant") as Button;
            Button revoke=shell.Window.FindName("ReviewTrustRevoke") as Button;
            bool inHost=false;
            if(card!=null) foreach(UIElement child in host.Children) if(child==card) inHost=true;
            ok(card!=null && inHost && state!=null && duration!=null && grant!=null && revoke!=null,
                "review trust card is created dynamically inside TrustHost");
            if(state==null || duration==null || grant==null || revoke==null) return;

            bool hourItem=false;
            foreach(object item in duration.Items) if((item as string)=="1 小时") hourItem=true;
            ok(hourItem,"review trust card offers a one-hour option");
            ok(state.Text.IndexOf("尚未核验",StringComparison.Ordinal)>=0 && !grant.IsEnabled && !revoke.IsEnabled,
                "review trust card starts disabled before a verified result is shown");

            shell.ReviewTrustTestConfirm(title=>false);
            DateTime at=DateTime.Now.AddMinutes(-1);
            var a=Review(PathA,'A',true,Publisher,at);
            var b=Review(PathB,'A',true,Publisher,at);
            shell.ShowFile(a);
            shell.RefreshReviewTrust();
            ok(grant.IsEnabled && state.Text.IndexOf("尚未标记",StringComparison.Ordinal)>=0 &&
               shell.ReviewTrustTestActiveCount()==0,
                "verified result enables manual trust but never grants automatically");

            bool asked=false; string askedTitle=null;
            shell.ReviewTrustTestConfirm(title=>{asked=true;askedTitle=title;return false;});
            shell.ReviewTrustTestGrantClick();
            ok(asked && !string.IsNullOrEmpty(askedTitle) && shell.ReviewTrustTestActiveCount()==0 &&
               state.Text.IndexOf("尚未标记",StringComparison.Ordinal)>=0,
                "cancelled confirmation leaves the version untrusted");

            shell.ReviewTrustTestConfirm(title=>{asked=true;askedTitle=title;return true;});
            duration.SelectedIndex=0;
            shell.ReviewTrustTestGrantClick();
            ok(shell.ReviewTrustTestActiveCount()==1 &&
               state.Text.IndexOf("已限期信任",StringComparison.Ordinal)>=0 &&
               state.Text.IndexOf("只标记核验时的版本",StringComparison.Ordinal)>=0 && revoke.IsEnabled,
                "confirmed one-hour trust marks only the verified version and enables revoke all");

            shell.ShowFile(b);
            shell.RefreshReviewTrust();
            ok(shell.ReviewTrustTestActiveCount()==1 &&
               state.Text.IndexOf("已限期信任",StringComparison.Ordinal)<0 && grant.IsEnabled,
                "trust for one path does not cover a same-name file in another directory");
            shell.ReviewTrustTestGrantClick();
            ok(shell.ReviewTrustTestActiveCount()==2 &&
               state.Text.IndexOf("已限期信任",StringComparison.Ordinal)>=0,
                "same-name file at a second path requires its own confirmation");

            shell.ShowFile(a);
            shell.RefreshReviewTrust();
            ok(shell.ReviewTrustTestActiveCount()==2 &&
               state.Text.IndexOf("已限期信任",StringComparison.Ordinal)>=0,
                "switching back keeps both trusted versions available");

            var changed=Review(PathA,'B',true,Publisher,DateTime.Now.AddMinutes(-1));
            shell.ShowFile(changed);
            shell.RefreshReviewTrust();
            ok(shell.ReviewTrustTestActiveCount()==1 &&
               state.Text.IndexOf("摘要已变化",StringComparison.Ordinal)>=0 &&
               state.Text.IndexOf("失效",StringComparison.Ordinal)>=0,
                "re-verifying a changed file invalidates only that path's marker");
            shell.ShowFile(a);
            shell.RefreshReviewTrust();
            ok(shell.ReviewTrustTestActiveCount()==1 &&
               state.Text.IndexOf("已限期信任",StringComparison.Ordinal)<0 &&
               state.Text.IndexOf("失效",StringComparison.Ordinal)>=0,
                "showing the previous verified result does not restore an invalidated marker");

            bool confirmCalled=false;
            shell.ReviewTrustTestConfirm(title=>{confirmCalled=true;return false;});
            shell.ReviewTrustTestRevokeClick();
            ok(!confirmCalled && shell.ReviewTrustTestActiveCount()==0 && !revoke.IsEnabled &&
               state.Text.IndexOf("已全部撤销",StringComparison.Ordinal)>=0,
                "revoke all clears every marker directly without another confirmation");

            var unsigned=Review(PathB,'C',false,null,DateTime.Now.AddMinutes(-1));
            shell.ShowFile(unsigned);
            shell.RefreshReviewTrust();
            ok(!grant.IsEnabled && state.Text.IndexOf("不符合标记条件",StringComparison.Ordinal)>=0,
                "unverified result cannot be trusted from the card");
        }
    }

    public sealed partial class Shell {
        internal void ReviewTrustTestConfirm(Func<string,bool> confirm) {
#if TEST
            testConfirm=confirm;
#endif
        }
        internal int ReviewTrustTestActiveCount() {
            return reviewTrustStore.ActiveCount;
        }
        internal void ReviewTrustTestGrantClick() {
            if(reviewTrustGrant!=null) reviewTrustGrant.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        internal void ReviewTrustTestRevokeClick() {
            if(reviewTrustRevoke!=null) reviewTrustRevoke.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
    }
}
