using System;
using System.Collections.Generic;

namespace ChengDun {
    internal static class ProgramReviewTests {
        static BaselineRow Row(string path,string state,string program) {
            return new BaselineRow {
                Path=path,State=state,Program=program??"",
                Address="1.1.1.1",Port=443,Transport="TCP"
            };
        }

        static Notice Alert(string path,string level,string program) {
            return new Notice {
                ProgramPath=path,Level=level,Program=program??"",
                Title="示例提醒",When=DateTime.UtcNow
            };
        }

        static ProgramReview Find(ProgramReview[] rows,string path) {
            foreach(ProgramReview row in rows)
                if(string.Equals(row.Path,path,StringComparison.OrdinalIgnoreCase)) return row;
            return null;
        }

        internal static void Run(Action<bool,string> ok) {
            if(ok==null) throw new ArgumentNullException("ok");

            var empty=ProgramReview.Build(null,null,null,null);
            ok(empty.Length==0,"empty input returns no review rows");
            var contextOnly=ProgramReview.Build(new BaselineRow[0],new Notice[0],
                new[]{@"C:\Only\startup.exe"," "},new[]{@"C:\Only\restricted.exe",null});
            ok(contextOnly.Length==0,"startup and restricted paths alone do not create rows");

            string pathA=@"C:\Examples\One\sync.exe";
            string pathA2=@"c:\examples\one\SYNC.EXE";
            string pathB=@"C:\Examples\Two\sync.exe";
            var rows=new List<BaselineRow> {
                null,
                Row(pathA,"新对端","sync.exe"),
                Row(pathA2,"基线内","SYNC.EXE"),
                Row(pathB,"基线内","sync.exe"),
                Row(null,"新对端","bad.exe"),
                Row("   ","新对端","blank.exe")
            };
            var notices=new List<Notice> {
                null,
                Alert(pathA2,"优先核实","sync.exe  ·  PID 200"),
                Alert(pathA,"关注","sync.exe"),
                Alert(pathB,"关注","sync.exe"),
                Alert(null,"优先核实","bad.exe"),
                Alert("  ","优先核实","blank.exe")
            };
            var reviews=ProgramReview.Build(rows,notices,
                new[]{pathA2.ToUpperInvariant()," ",@"C:\Only\startup.exe"},
                new[]{pathB.ToUpperInvariant()});
            var a=Find(reviews,pathA);
            var b=Find(reviews,pathB);
            ok(reviews.Length==2 && a!=null && b!=null,
                "review merges case-insensitive paths, isolates same name elsewhere and ignores missing paths");
            ok(a.Program=="sync.exe" && string.Equals(a.Path,pathA,StringComparison.OrdinalIgnoreCase)
                && a.Endpoints==2 && a.NewCount==1 && a.Alerts==2 && a.Urgent==1
                && a.Startup && !a.Restricted,
                "review aggregates rows, notices and startup context per path");
            ok(b.Program=="sync.exe" && b.Endpoints==1 && b.NewCount==0 && b.Alerts==1 && b.Urgent==0
                && !b.Startup && b.Restricted,
                "review keeps same-named program at another path separate");

            string obsPath=@"C:\z\observe.exe";
            string newOnly=@"C:\b\new.exe";
            string normalOnly=@"C:\a\normal.exe";
            string urgentOne=@"C:\z\urgent.exe";
            string comboTwo=@"C:\c\combo.exe";
            string comboOne=@"C:\a\combo.exe";
            var priorityRows=new List<BaselineRow> {
                Row(obsPath,"基线内","observe.exe"),
                Row(newOnly,"新对端","new.exe"),
                Row(normalOnly,"基线内","normal.exe"),
                Row(comboTwo,"新对端","combo.exe"),
                Row(comboOne,"新对端","combo.exe")
            };
            var priorityNotices=new List<Notice> {
                Alert(urgentOne,"优先核实","urgent.exe"),
                Alert(normalOnly,"关注","normal.exe"),
                Alert(comboTwo,"关注","combo.exe"),
                Alert(comboTwo,"关注","combo.exe"),
                Alert(comboOne,"关注","combo.exe")
            };
            var ordered=ProgramReview.Build(priorityRows,priorityNotices,
                new[]{obsPath},new[]{obsPath});
            ok(ordered.Length==6
                && ordered[0].Path==comboTwo
                && ordered[1].Path==comboOne
                && ordered[2].Path==urgentOne
                && ordered[3].Path==normalOnly
                && ordered[4].Path==newOnly
                && ordered[5].Path==obsPath,
                "review sorts by priority, alert count and stable path order");
            ok(Find(ordered,obsPath).Priority=="观察中"
                && Find(ordered,obsPath).Startup && Find(ordered,obsPath).Restricted,
                "startup and restriction context do not raise priority");
            ok(Find(ordered,comboTwo).Priority=="优先核实"
                && Find(ordered,comboOne).Priority=="优先核实"
                && Find(ordered,urgentOne).Priority=="优先核实"
                && Find(ordered,normalOnly).Priority=="建议核对"
                && Find(ordered,newOnly).Priority=="建议核对",
                "priority follows urgent alert and alert plus new endpoint rules");
            var sample=Find(ordered,comboOne);
            ok(!string.IsNullOrEmpty(sample.Reason) && !string.IsNullOrEmpty(sample.Advice)
                && !sample.Reason.Contains("安全") && !sample.Reason.Contains("恶意")
                && !sample.Advice.Contains("安全") && !sample.Advice.Contains("恶意"),
                "review provides short neutral reason and advice");

            CheckFolders(ok);
        }

        static void CheckFolders(Action<bool,string> ok) {
            var legacy=new ProgramReview {Path=@"C:\Examples\Office\bin\sync.exe"};
            ok(legacy.Folder=="bin","standalone folder keeps legacy display");
            var legacyRoot=new ProgramReview {Path=@"C:\sync.exe"};
            ok(legacyRoot.Folder==@"C:\","standalone root keeps drive root display");

            string one=@"C:\Examples\One\sync.exe";
            string two=@"C:\Examples\Two\sync.exe";
            var distinct=ProgramReview.Build(new[]{
                Row(one,"新对端","sync.exe"),Row(two,"基线内","sync.exe")
            },null,null,null);
            ok(Find(distinct,one).Folder=="One" && Find(distinct,two).Folder=="Two",
                "different parent folders keep the legacy folder display");

            string alpha=@"C:\Apps\Shared\alpha.exe";
            string beta=@"C:\Tools\Shared\beta.exe";
            var otherNames=ProgramReview.Build(new[]{
                Row(alpha,"新对端","alpha.exe"),Row(beta,"新对端","beta.exe")
            },null,null,null);
            ok(Find(otherNames,alpha).Folder=="Shared" && Find(otherNames,beta).Folder=="Shared",
                "different program names with the same folder are not expanded");

            string office=@"C:\Examples\Office\bin\sync.exe";
            string personal=@"C:\Examples\Personal\bin\sync.exe";
            string tools=@"C:\Examples\Utilities\tools\sync.exe";
            var sameName=ProgramReview.Build(new[]{
                Row(office,"新对端","sync.exe"),
                Row(personal,"新对端","sync.exe"),
                Row(tools,"基线内","sync.exe")
            },null,null,null);
            ok(Find(sameName,office).Folder==@"Office\bin"
                && Find(sameName,personal).Folder==@"Personal\bin"
                && Find(sameName,tools).Folder=="tools",
                "same-named programs with the same parent folder use shortest distinct suffixes");

            string mixA=@"C:\x\Office\bin\sync.exe";
            string mixB=@"C:\y\Office\bin\sync.exe";
            string mixC=@"C:\z\Personal\bin\sync.exe";
            var mixed=ProgramReview.Build(new[]{
                Row(mixA,"新对端","sync.exe"),
                Row(mixB,"新对端","sync.exe"),
                Row(mixC,"基线内","sync.exe")
            },null,null,null);
            ok(Find(mixed,mixA).Folder==@"x\Office\bin"
                && Find(mixed,mixB).Folder==@"y\Office\bin"
                && Find(mixed,mixC).Folder==@"Personal\bin",
                "each colliding program expands only as far as it needs");

            string caseA=@"C:\Root\Office\bin\sync.exe";
            string caseB=@"C:\Other\office\BIN\SYNC.EXE";
            var cased=ProgramReview.Build(new[]{
                Row(caseA,"新对端","sync.exe"),Row(caseB,"新对端","SYNC.EXE")
            },null,null,null);
            ok(Find(cased,caseA).Folder==@"Root\Office\bin"
                && Find(cased,caseB).Folder==@"Other\office\BIN",
                "case-insensitive folder collisions expand to the first distinct suffix");

            string driveC=@"C:\Office\bin\sync.exe";
            string driveD=@"D:\Office\bin\sync.exe";
            var crossDrive=ProgramReview.Build(new[]{
                Row(driveC,"新对端","sync.exe"),Row(driveD,"新对端","sync.exe")
            },null,null,null);
            ok(Find(crossDrive,driveC).Folder==@"C:\Office\bin"
                && Find(crossDrive,driveD).Folder==@"D:\Office\bin",
                "cross-drive collisions include the drive root");

            string shortC=@"C:\bin\sync.exe";
            string shortD=@"D:\bin\sync.exe";
            var shortDrive=ProgramReview.Build(new[]{
                Row(shortC,"新对端","sync.exe"),Row(shortD,"新对端","sync.exe")
            },null,null,null);
            ok(Find(shortDrive,shortC).Folder==@"C:\bin"
                && Find(shortDrive,shortD).Folder==@"D:\bin",
                "drive prefix distinguishes folders directly under the drive root");

            string rootC=@"C:\sync.exe";
            string rootD=@"D:\sync.exe";
            string nested=@"C:\Apps\sync.exe";
            var roots=ProgramReview.Build(new[]{
                Row(rootC,"新对端","sync.exe"),
                Row(rootD,"新对端","sync.exe"),
                Row(nested,"基线内","sync.exe")
            },null,null,null);
            ok(Find(roots,rootC).Folder==@"C:\"
                && Find(roots,rootD).Folder==@"D:\"
                && Find(roots,nested).Folder=="Apps",
                "drive-root programs keep their legacy root folder display");

            var manyRows=new List<BaselineRow>();
            var manyPaths=new List<string>();
            for(int i=0;i<200;i++) {
                string path=@"C:\Batch\v"+i.ToString()+@"\bin\sync.exe";
                manyPaths.Add(path);
                manyRows.Add(Row(path,"基线内","sync.exe"));
            }
            var many=ProgramReview.Build(manyRows,null,null,null);
            bool manyOk=many.Length==manyPaths.Count;
            for(int i=0;i<manyPaths.Count && manyOk;i++) {
                ProgramReview item=Find(many,manyPaths[i]);
                if(item==null || item.Folder!=@"v"+i.ToString()+@"\bin") manyOk=false;
            }
            ok(manyOk,"many same-named programs keep shortest distinguishing suffixes");
        }
    }
}
