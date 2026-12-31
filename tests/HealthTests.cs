using System;
using System.Collections.Generic;
using System.Linq;

namespace ChengDun {
    public static class HealthTests {
        sealed class Fields {
            readonly Dictionary<string, object> values = new Dictionary<string, object>();
            readonly HashSet<string> failing = new HashSet<string>();

            public Fields Set(string name, object value) { values[name] = value; return this; }
            public Fields Fail(string name) { failing.Add(name); return this; }
            public object Read(string name) {
                if (failing.Contains(name)) throw new InvalidOperationException("Injected read failure");
                object value;
                return values.TryGetValue(name, out value) ? value : null;
            }
        }

        static Fields Full() {
            return new Fields()
                .Set("AntivirusEnabled", true)
                .Set("RealTimeProtectionEnabled", true)
                .Set("AntivirusSignatureAge", 1)
                .Set("IsTamperProtected", true);
        }

        static Check[] Parse(Fields fields) {
            return Health.ParseDefender(name => fields.Read(name));
        }

        static Check Find(Check[] checks, string item) {
            var matches = checks.Where(x => x.Item == item).ToArray();
            if (matches.Length != 1) throw new InvalidOperationException("Expected exactly one row for " + item + ", got " + matches.Length);
            return matches[0];
        }

        static int Count(Check[] checks, string item) {
            return checks.Count(x => x.Item == item);
        }

        static bool OneRealTime(Check[] checks) {
            return Count(checks, "实时防病毒") == 1;
        }

        public static void Run(Action<bool,string> ok) {
            if (ok == null) throw new ArgumentNullException("ok");

            var checks = Parse(Full());
            ok(checks.Length == 3 && OneRealTime(checks), "normal Defender rows and one real-time row");
            ok(Find(checks, "实时防病毒").Level == "正常" && Find(checks, "病毒库更新").Level == "正常"
                && Find(checks, "防篡改保护").Level == "正常", "normal Defender status");
            ok(Find(checks, "病毒库更新").Text.Contains("1 天"), "normal signature age text");

            checks = Parse(Full().Set("AntivirusSignatureAge", 0));
            ok(Find(checks, "病毒库更新").Level == "正常" && Find(checks, "病毒库更新").Text.Contains("0 天"),
                "boundary: real zero-day signature age is normal");
            checks = Parse(Full().Set("AntivirusSignatureAge", 3));
            ok(Find(checks, "病毒库更新").Level == "正常", "boundary: age 3 is normal");
            checks = Parse(Full().Set("AntivirusSignatureAge", 4));
            ok(Find(checks, "病毒库更新").Level == "关注", "boundary: age 4 needs attention");
            checks = Parse(Full().Set("AntivirusSignatureAge", (uint)5));
            ok(Find(checks, "病毒库更新").Level == "关注", "boundary: unsigned age accepted");
            checks = Parse(Full().Set("AntivirusSignatureAge", -1));
            ok(Find(checks, "病毒库更新").Level == "未知" && !Find(checks, "病毒库更新").Text.Contains("天"),
                "boundary: negative age is unknown");
            checks = Parse(Full().Set("AntivirusSignatureAge", (long)int.MaxValue + 1));
            ok(Find(checks, "病毒库更新").Level == "未知", "boundary: oversized age is unknown");

            checks = Parse(Full().Set("AntivirusSignatureAge", null));
            ok(Find(checks, "病毒库更新").Level == "未知" && OneRealTime(checks)
                && Find(checks, "实时防病毒").Level == "正常" && Find(checks, "防篡改保护").Level == "正常",
                "null signature age is unknown and does not affect other rows");
            checks = Parse(Full().Set("AntivirusSignatureAge", "0"));
            ok(Find(checks, "病毒库更新").Level == "未知" && !Find(checks, "病毒库更新").Text.Contains("0 天"),
                "invalid signature age type is unknown, not zero days");
            checks = Parse(Full().Set("AntivirusSignatureAge", 1.5));
            ok(Find(checks, "病毒库更新").Level == "未知", "fractional signature age is unknown");

            var missingAge = new Fields()
                .Set("AntivirusEnabled", true)
                .Set("RealTimeProtectionEnabled", true)
                .Set("IsTamperProtected", true);
            checks = Parse(missingAge);
            ok(Find(checks, "病毒库更新").Level == "未知" && OneRealTime(checks),
                "missing signature age is unknown");
            ok(Find(checks, "实时防病毒").Level == "正常" && Find(checks, "防篡改保护").Level == "正常",
                "missing signature age does not affect other rows");

            checks = Parse(Full().Set("IsTamperProtected", null));
            ok(Find(checks, "防篡改保护").Level == "未知" && OneRealTime(checks)
                && Find(checks, "实时防病毒").Level == "正常" && Find(checks, "病毒库更新").Level == "正常",
                "null tamper flag is unknown and isolated");

            var missingTamper = new Fields()
                .Set("AntivirusEnabled", true)
                .Set("RealTimeProtectionEnabled", true)
                .Set("AntivirusSignatureAge", 2);
            checks = Parse(missingTamper);
            ok(Find(checks, "防篡改保护").Level == "未知" && OneRealTime(checks),
                "missing tamper field is unknown");

            checks = Parse(Full().Set("IsTamperProtected", "true"));
            ok(Find(checks, "防篡改保护").Level == "未知" && Find(checks, "病毒库更新").Level == "正常",
                "invalid tamper type is unknown and isolated");

            checks = Parse(Full().Set("IsTamperProtected", false));
            ok(Find(checks, "防篡改保护").Level == "关注" && Find(checks, "防篡改保护").Text == "未开启",
                "tamper disabled needs attention");

            var missingActive = new Fields()
                .Set("RealTimeProtectionEnabled", true)
                .Set("AntivirusSignatureAge", 1)
                .Set("IsTamperProtected", true);
            checks = Parse(missingActive);
            ok(checks.Length == 1 && Find(checks, "实时防病毒").Level == "未知",
                "missing AntivirusEnabled is unknown only");

            checks = Parse(Full().Set("AntivirusEnabled", null));
            ok(checks.Length == 1 && Find(checks, "实时防病毒").Level == "未知",
                "null AntivirusEnabled is unknown only");

            var missingRealtime = new Fields()
                .Set("AntivirusEnabled", true)
                .Set("AntivirusSignatureAge", 1)
                .Set("IsTamperProtected", true);
            checks = Parse(missingRealtime);
            ok(checks.Length == 1 && Find(checks, "实时防病毒").Level == "未知",
                "missing RealTimeProtectionEnabled is unknown only");

            checks = Parse(Full().Set("RealTimeProtectionEnabled", null));
            ok(checks.Length == 1 && Find(checks, "实时防病毒").Level == "未知",
                "null RealTimeProtectionEnabled is unknown only");

            checks = Parse(Full().Set("AntivirusEnabled", "true"));
            ok(checks.Length == 1 && Find(checks, "实时防病毒").Level == "未知",
                "invalid AntivirusEnabled type is unknown");

            checks = Parse(Full().Set("RealTimeProtectionEnabled", 1));
            ok(checks.Length == 1 && Find(checks, "实时防病毒").Level == "未知",
                "invalid RealTimeProtectionEnabled type is unknown");

            checks = Parse(Full().Fail("AntivirusSignatureAge"));
            ok(Find(checks, "病毒库更新").Level == "未知" && OneRealTime(checks)
                && Find(checks, "实时防病毒").Level == "正常" && Find(checks, "防篡改保护").Level == "正常",
                "signature age read exception is unknown and isolated");

            checks = Parse(Full().Fail("IsTamperProtected"));
            ok(Find(checks, "防篡改保护").Level == "未知" && OneRealTime(checks)
                && Find(checks, "实时防病毒").Level == "正常" && Find(checks, "病毒库更新").Level == "正常",
                "tamper read exception is unknown and isolated");

            checks = Parse(Full().Fail("RealTimeProtectionEnabled"));
            ok(checks.Length == 1 && Find(checks, "实时防病毒").Level == "未知",
                "real-time read exception is unknown only");

            checks = Health.ParseDefender(null);
            ok(checks.Length == 1 && Find(checks, "实时防病毒").Level == "未知",
                "null field source is unknown only");

            checks = Parse(Full().Set("AntivirusEnabled", false).Set("RealTimeProtectionEnabled", false)
                .Set("AntivirusSignatureAge", 0).Set("IsTamperProtected", false));
            ok(checks.Length == 1 && Find(checks, "实时防病毒").Level == "待核实"
                && Find(checks, "实时防病毒").Text.Contains("未处于主动实时防护"),
                "third-party takeover remains review without signature row");

            checks = Parse(Full().Set("AntivirusEnabled", false).Set("RealTimeProtectionEnabled", true));
            ok(checks.Length == 1 && Find(checks, "实时防病毒").Level == "待核实",
                "AntivirusEnabled false remains review");

            checks = Parse(Full().Set("AntivirusEnabled", true).Set("RealTimeProtectionEnabled", false));
            ok(checks.Length == 1 && Find(checks, "实时防病毒").Level == "待核实",
                "RealTimeProtectionEnabled false remains review");

            var sparseThirdParty = new Fields()
                .Set("AntivirusEnabled", false)
                .Set("RealTimeProtectionEnabled", false);
            checks = Parse(sparseThirdParty);
            ok(checks.Length == 1 && Find(checks, "实时防病毒").Level == "待核实"
                && Count(checks, "病毒库更新") == 0 && Count(checks, "防篡改保护") == 0,
                "third-party takeover does not fabricate signature or tamper rows");
        }
    }
}
