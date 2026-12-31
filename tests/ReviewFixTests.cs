using System;
using System.Collections.Generic;
using System.Windows.Controls;

namespace ChengDun {
    public static class ReviewFixTests {
        static bool HasFailure(string text) {
            return text.Contains("未能读取") || text.Contains("读取失败");
        }

        static FirewallRow Rule(string path) {
            var id=Guid.NewGuid();
            var row=new FirewallRow {
                Name=FirewallRow.Prefix+id.ToString("N"),
                Application=path,
                Active=true,
                Block=true,
                Outbound=true,
                Unrestricted=true,
                Profiles=7,
                Protocol=256,
                Description=FirewallRow.Tag,
                Group="ChengDun"
            };
            row.Owned=true;
            return row;
        }

        public static void Run(Action<bool,string> ok) {
            if(ok==null) throw new ArgumentNullException("ok");

            // 1. Timeline notice keeps the original, full path and start time.
            var timeline=new Timeline();
            var started=new DateTime(2026,1,2,3,4,5,DateTimeKind.Utc);
            var notice=new Notice {
                When=new DateTime(2026,1,2,3,5,6,DateTimeKind.Utc),
                Title="新对端",
                Program="sync.exe",
                ProgramPath=@"C:\Examples\One\sync.exe",
                Started=started,
                Level="关注",
                Evidence="模拟证据",
                Advice="模拟建议"
            };
            timeline.AddNotice(notice);
            var entries=timeline.Filter("提醒","");
            ok(entries.Length==1 && entries[0].Original==notice && entries[0].Category=="提醒"
                && entries[0].Detail.Contains(@"C:\Examples\One\sync.exe")
                && entries[0].Detail.Contains(started.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")),
                "timeline AddNotice keeps original, full path and start time");
            ok(timeline.Filter("提醒",@"C:\Examples\One\sync.exe").Length==1,
                "timeline filters alert by full program path");

            // 2. Pending-only filter and DNS detail.
            timeline.Add(DateTime.Now.AddMinutes(-1),"提醒","已核对示例","DETAIL");
            var reviewed=timeline.Filter("提醒","已核对示例")[0];
            reviewed.Reviewed=true;
            ok(timeline.Filter("提醒","",true).Length==1
                && timeline.Filter("提醒","",true)[0]==entries[0]
                && timeline.Filter(null,null).Length==2,
                "timeline pendingOnly hides reviewed entries and combines with category");

            string dns=Timeline.DnsChangeDetail("以太网 2",
                new[]{"192.0.2.77","192.0.2.88"},
                new[]{"9.9.9.9","149.112.112.112"});
            ok(dns.Contains("以太网 2")
                && dns.Contains("192.0.2.77") && dns.Contains("192.0.2.88")
                && dns.Contains("9.9.9.9") && dns.Contains("149.112.112.112")
                && dns.Contains("Quad9")
                && (dns.Contains("未使用") || dns.Contains("安全地址")),
                "timeline DNS detail shows adapter, old/new addresses and Quad9 status");
            bool dnsSafe=true;
            try {
                string unknown=Timeline.DnsChangeDetail(null,null,new string[0]);
                dnsSafe=!string.IsNullOrEmpty(unknown) && unknown.Contains("Quad9");
            } catch { dnsSafe=false; }
            ok(dnsSafe,"timeline DNS detail handles missing adapter and empty lists");

            // 3. Firewall failure stays visible through search/filter until a successful refresh.
            using(var shell=new Shell()) {
                var row=Rule(@"C:\Examples\Demo\sync.exe");
                shell.ApplyRules(new List<FirewallRow>{row});
                ok(shell.ReviewFixRuleSummary().Contains("1 / 1"),
                    "firewall successful apply shows match counts");

                shell.RuleReadFailed(new InvalidOperationException("模拟读取失败"));
                string failed=shell.ReviewFixRuleSummary();
                ok(HasFailure(failed) && failed.Contains("刷新"),
                    "firewall read failure keeps message and refresh guidance");

                shell.ReviewFixSetRuleSearch("限制出站");
                string searched=shell.ReviewFixRuleSummary();
                ok(HasFailure(searched) && searched.Contains("刷新"),
                    "firewall failure survives search change");

                shell.ReviewFixSetRuleSearch("");
                shell.ReviewFixSetOwned(true);
                string filtered=shell.ReviewFixRuleSummary();
                ok(HasFailure(filtered) && filtered.Contains("刷新"),
                    "firewall failure survives filter change");

                shell.ReviewFixSetOwned(false);
                shell.ApplyRules(new List<FirewallRow>{row});
                string restored=shell.ReviewFixRuleSummary();
                ok(!HasFailure(restored) && restored.Contains("1 / 1"),
                    "firewall success clears failure and restores counts");

                // 4. Display name, full path and raw rule name all match the same rule.
                shell.ReviewFixSetRuleSearch("限制出站");
                bool display=shell.ReviewFixRuleCount()==1;
                shell.ReviewFixSetRuleSearch(@"C:\Examples\Demo\sync.exe");
                bool path=shell.ReviewFixRuleCount()==1;
                shell.ReviewFixSetRuleSearch(row.Name);
                bool raw=shell.ReviewFixRuleCount()==1;
                ok(display && path && raw,
                    "firewall search matches DisplayName, full path and raw name");
            }
        }
    }

    public sealed partial class Shell {
        internal void ReviewFixSetRuleSearch(string text) {
            Get<TextBox>("RuleSearch").Text=text;
            FilterRules();
        }
        internal void ReviewFixSetOwned(bool owned) {
            Get<CheckBox>("OwnedRules").IsChecked=owned;
            FilterRules();
        }
        internal string ReviewFixRuleSummary() {
            return Get<TextBlock>("RuleSummary").Text;
        }
        internal int ReviewFixRuleCount() {
            return Get<DataGrid>("FirewallGrid").Items.Count;
        }
    }
}
