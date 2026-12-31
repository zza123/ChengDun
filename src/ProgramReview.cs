using System;
using System.Collections.Generic;

namespace ChengDun {
    internal sealed class ProgramReview {
        public string Program {get;set;}
        public string Path {get;set;}
        string folderOverride;
        public string Folder {
            get {
                if(folderOverride!=null) return folderOverride;
                return LegacyFolder(Path);
            }
        }

        static string LegacyFolder(string path) {
            if(string.IsNullOrEmpty(path)) return "";
            int stop=path.LastIndexOf('\\');
            if(stop<=2) return path.Substring(0,Math.Max(0,stop+1));
            int start=path.LastIndexOf('\\',stop-1)+1;
            return path.Substring(start,stop-start);
        }
        public string Priority {get;set;}
        public string Reason {get;set;}
        public string Advice {get;set;}
        public int Endpoints {get;set;}
        public bool Incomplete {get;set;}
        public bool HistoryOnly {get;set;}
        public string StatusLabel {get{return HistoryOnly?"仅历史基线":Priority;}}
        public string NewLabel {get{return Incomplete?(NewCount>0?NewCount+"+":"未比较"):NewCount.ToString();}}
        public int NewCount {get;set;}
        public int Alerts {get;set;}
        public int Urgent {get;set;}
        public bool Startup {get;set;}
        public bool Restricted {get;set;}

        sealed class Group {
            public string Program,Path;
            public int Endpoints,NewCount,Alerts,Urgent;
            public bool Startup,Restricted,Observed,Incomplete;
        }

        sealed class FolderState {
            public ProgramReview Review;
            public string Text;
            public int Stop;
            public int Start;
            public bool Expandable;

            public bool TryExpand() {
                if(!Expandable || Stop<=2) return false;
                string path=Review.Path;
                if(string.IsNullOrEmpty(path)) return false;
                int previous=Start-1;
                if(previous<0) return false;
                int before=previous-1;
                int slash=before>=0?path.LastIndexOf('\\',before):-1;
                int next=slash+1;
                if(next<0 || next>=Start) return false;
                string text=path.Substring(next,Stop-next);
                if(string.Equals(text,Text,StringComparison.Ordinal)) return false;
                Start=next;
                Text=text;
                Expandable=next>0;
                return true;
            }
        }

        static FolderState StateFor(ProgramReview review) {
            string path=review.Path??"";
            var state=new FolderState {
                Review=review,
                Text=LegacyFolder(path),
                Stop=path.LastIndexOf('\\')
            };
            if(state.Stop>2) {
                state.Start=path.LastIndexOf('\\',state.Stop-1)+1;
                state.Expandable=state.Start>0;
            } else {
                state.Start=state.Stop;
                state.Expandable=false;
            }
            return state;
        }

        static void AssignFolders(List<ProgramReview> reviews) {
            var buckets=new Dictionary<string,List<ProgramReview>>(StringComparer.OrdinalIgnoreCase);
            foreach(ProgramReview review in reviews) {
                string program=review.Program??"";
                List<ProgramReview> bucket;
                if(!buckets.TryGetValue(program,out bucket)) {
                    bucket=new List<ProgramReview>();
                    buckets.Add(program,bucket);
                }
                bucket.Add(review);
            }
            foreach(List<ProgramReview> bucket in buckets.Values) {
                if(bucket.Count<2) continue;
                var pending=new List<FolderState>(bucket.Count);
                foreach(ProgramReview review in bucket) pending.Add(StateFor(review));
                while(pending.Count>0) {
                    var groups=new Dictionary<string,List<FolderState>>(StringComparer.OrdinalIgnoreCase);
                    foreach(FolderState state in pending) {
                        string key=state.Text??"";
                        List<FolderState> group;
                        if(!groups.TryGetValue(key,out group)) {
                            group=new List<FolderState>();
                            groups.Add(key,group);
                        }
                        group.Add(state);
                    }
                    var next=new List<FolderState>();
                    foreach(List<FolderState> group in groups.Values) {
                        if(group.Count==1) {
                            group[0].Review.folderOverride=group[0].Text;
                            continue;
                        }
                        bool anyExpand=false;
                        bool expanded=true;
                        foreach(FolderState state in group) {
                            if(!state.Expandable) continue;
                            anyExpand=true;
                            if(!state.TryExpand()) {expanded=false;break;}
                        }
                        if(!anyExpand || !expanded) {
                            foreach(FolderState state in group) state.Review.folderOverride=state.Review.Path;
                        } else {
                            next.AddRange(group);
                        }
                    }
                    pending=next;
                }
            }
        }

        static HashSet<string> PathSet(IEnumerable<string> paths) {
            var set=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if(paths==null) return set;
            foreach(string path in paths)
                if(!string.IsNullOrWhiteSpace(path)) set.Add(path.Trim());
            return set;
        }

        static string NameFor(string path,string fallback) {
            string name=System.IO.Path.GetFileName(path);
            if(!string.IsNullOrWhiteSpace(name)) return name;
            if(!string.IsNullOrWhiteSpace(fallback)) {
                string text=fallback.Trim();
                int marker=text.IndexOf("  ·  PID ",StringComparison.Ordinal);
                if(marker>=0) text=text.Substring(0,marker).Trim();
                if(text.Length>0) return text;
            }
            return path;
        }

        static Group Get(Dictionary<string,Group> groups,string rawPath,string fallbackProgram) {
            string path=rawPath.Trim();
            Group group;
            if(!groups.TryGetValue(path,out group)) {
                group=new Group {Path=path,Program=NameFor(path,fallbackProgram)};
                groups.Add(path,group);
            }
            return group;
        }

        static string Context(bool startup,bool restricted) {
            if(startup && restricted) return "启动项、有出站限制规则";
            if(startup) return "启动项";
            if(restricted) return "有出站限制规则";
            return "";
        }

        public static ProgramReview[] Build(
            IEnumerable<BaselineRow> rows,
            IEnumerable<Notice> notices,
            IEnumerable<string> startupPaths,
            IEnumerable<string> restrictedPaths, IEnumerable<string> incompletePaths=null) {
            var groups=new Dictionary<string,Group>(StringComparer.OrdinalIgnoreCase);
            if(rows!=null) foreach(BaselineRow row in rows) {
                if(row==null || string.IsNullOrWhiteSpace(row.Path)) continue;
                Group group=Get(groups,row.Path,row.Program);
                group.Endpoints++;
                if(row.Samples>0 || row.State!="基线内") group.Observed=true;
                if(string.Equals((row.State??"").Trim(),"新对端",StringComparison.OrdinalIgnoreCase)) group.NewCount++;
            }
            if(incompletePaths!=null)foreach(string path in incompletePaths)
                if(!string.IsNullOrWhiteSpace(path))Get(groups,path,"").Incomplete=true;
            if(notices!=null) foreach(Notice notice in notices) {
                if(notice==null || string.IsNullOrWhiteSpace(notice.ProgramPath)) continue;
                Group group=Get(groups,notice.ProgramPath,notice.Program);
                group.Alerts++;
                if(string.Equals((notice.Level??"").Trim(),"优先核实",StringComparison.OrdinalIgnoreCase)) group.Urgent++;
            }
            var startup=PathSet(startupPaths);
            var restricted=PathSet(restrictedPaths);
            var result=new List<ProgramReview>(groups.Count);
            foreach(Group group in groups.Values) {
                group.Startup=startup.Contains(group.Path);
                group.Restricted=restricted.Contains(group.Path);
                bool hasAlerts=group.Alerts>0;
                bool hasNew=group.NewCount>0;
                string priority;
                if(group.Urgent>0 || (hasAlerts && hasNew)) priority="优先核实";
                else if(hasAlerts || hasNew || group.Incomplete) priority="建议核对";
                else priority="观察中";
                bool historyOnly=!group.Observed && !group.Incomplete && !hasAlerts;
                string reason;
                if(group.Urgent>0) {
                    reason=group.Alerts>group.Urgent?
                        "共 "+group.Alerts+" 条提醒，其中 "+group.Urgent+" 条优先核实":
                        "有 "+group.Urgent+" 条优先核实提醒";
                } else if(hasAlerts && hasNew) {
                    reason="有 "+group.Alerts+" 条提醒，另有 "+group.NewCount+" 个新对端";
                } else if(hasAlerts) {
                    reason="有 "+group.Alerts+" 条提醒";
                } else if(hasNew) {
                    reason="记录到 "+group.NewCount+" 个新对端";
                } else {
                    reason=group.Incomplete?"本次有对端未能纳入比较":historyOnly?"已恢复 "+group.Endpoints+" 个已确认对端":"已记录 "+group.Endpoints+" 个对端，暂无提醒或新对端";
                }
                if(group.Incomplete)reason="比较不完整，基线曾达到容量上限。"+reason;
                string context=Context(group.Startup,group.Restricted);
                if(context.Length>0) reason+="（"+context+"）";
                string advice=priority=="优先核实"?
                    "先核对原提醒、程序路径和启动时间，再决定后续处理。":
                    priority=="建议核对"?
                    (group.Incomplete?"请检查实时联网，并在清理基线后重新观察。":"核对提醒内容或新对端的用途，确认是否符合预期。"):
                    historyOnly?"历史基线仅用于与后续观测比较。":
                    "当前仅有观察记录，可在出现提醒或新对端时再核对。";
                result.Add(new ProgramReview {
                    Program=group.Program,Path=group.Path,Priority=priority,HistoryOnly=historyOnly,Incomplete=group.Incomplete,Reason=reason,Advice=advice,
                    Endpoints=group.Endpoints,NewCount=group.NewCount,Alerts=group.Alerts,Urgent=group.Urgent,
                    Startup=group.Startup,Restricted=group.Restricted
                });
            }
            AssignFolders(result);
            result.Sort(delegate(ProgramReview a,ProgramReview b) {
                int c=Rank(a.Priority).CompareTo(Rank(b.Priority));
                if(c!=0) return c;
                c=b.Alerts.CompareTo(a.Alerts);
                if(c!=0) return c;
                c=StringComparer.OrdinalIgnoreCase.Compare(a.Path,b.Path);
                if(c!=0) return c;
                return StringComparer.Ordinal.Compare(a.Path,b.Path);
            });
            return result.ToArray();
        }

        static int Rank(string priority) {
            if(priority=="优先核实") return 0;
            if(priority=="建议核对") return 1;
            return 2;
        }
    }
}
