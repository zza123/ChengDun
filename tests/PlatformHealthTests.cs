using System;

namespace ChengDun {
    public static class PlatformHealthTests {
        public static void Run(Action<bool,string> ok) {
            if (ok == null) throw new ArgumentNullException("ok");

            Check check = PlatformHealth.ParseBitLocker("C:", 1);
            ok(check.Item == "系统盘 BitLocker" && check.Level == "正常", "BitLocker normal label and level");
            ok(check.Text.Contains("C:") && check.Text.Contains("已开启"), "BitLocker normal text");
            ok(!string.IsNullOrEmpty(check.Action), "BitLocker has action guidance");

            check = PlatformHealth.ParseSecureBoot(1);
            ok(check.Item == "安全启动" && check.Level == "正常" && check.Text.Contains("已开启"), "Secure Boot normal");
            ok(!string.IsNullOrEmpty(check.Action), "Secure Boot has action guidance");

            check = PlatformHealth.ParseTpm(true, true);
            ok(check.Item == "TPM" && check.Level == "正常" && check.Text.Contains("快照")
                && check.Text.Contains("已启用") && check.Text.Contains("已激活"), "TPM normal snapshot");
            ok(check.Action.Contains("不代表持续监测") && check.Action.Contains("快照"), "TPM boundary wording");

            check = PlatformHealth.ParseUac(1);
            ok(check.Item == "UAC" && check.Level == "正常" && check.Text.Contains("已启用"), "UAC normal");
            ok(check.Text.Contains("本地策略") && check.Action.Contains("策略") && check.Action.Contains("不代表"),
                "UAC policy boundary wording");

            check = PlatformHealth.ParseBitLocker("C:", 0);
            ok(check.Level == "关注" && check.Text.Contains("未开启"), "BitLocker off needs attention");
            check = PlatformHealth.ParseBitLocker("C:", 2);
            ok(check.Level == "未知" && check.Text.Contains("未知"), "BitLocker unknown status");
            check = PlatformHealth.ParseBitLocker("C:", 3);
            ok(check.Level == "未知", "BitLocker out-of-range status unknown");
            check = PlatformHealth.ParseBitLocker("C:", -1);
            ok(check.Level == "未知", "BitLocker negative status unknown");
            check = PlatformHealth.ParseBitLocker("C:", null);
            ok(check.Level == "未知" && !check.Text.Contains("未开启"), "BitLocker missing status unknown");
            check = PlatformHealth.ParseBitLocker("C:", "1");
            ok(check.Level == "未知", "BitLocker invalid string status unknown");
            check = PlatformHealth.ParseBitLocker("C:", true);
            ok(check.Level == "未知", "BitLocker invalid bool status unknown");
            check = PlatformHealth.ParseBitLocker("C:", 1.0);
            ok(check.Level == "未知", "BitLocker fractional status unknown");
            check = PlatformHealth.ParseBitLocker("C:", DBNull.Value);
            ok(check.Level == "未知", "BitLocker DBNull status unknown");
            check = PlatformHealth.ParseBitLocker("C:", (uint)1);
            ok(check.Level == "正常", "BitLocker unsigned status accepted");
            check = PlatformHealth.ParseBitLocker("C:", (long)0);
            ok(check.Level == "关注", "BitLocker long status accepted");
            check = PlatformHealth.ParseBitLocker(null, 1);
            ok(check.Level == "未知" && !check.Text.Contains("已开启"), "BitLocker missing drive unknown");
            check = PlatformHealth.ParseBitLocker("", 0);
            ok(check.Level == "未知" && !check.Text.Contains("未开启"), "BitLocker empty drive unknown");

            ok(PlatformHealth.ParseSystemDrive(@"C:\Windows", @"D:\Windows") == "C:", "system drive prefers SystemDrive");
            ok(PlatformHealth.ParseSystemDrive(null, @"C:\Windows\System32") == "C:", "system drive falls back to system directory");
            ok(PlatformHealth.ParseSystemDrive("c:\\", null) == "C:", "system drive normalizes case and root");
            ok(PlatformHealth.ParseSystemDrive("C:", null) == "C:", "system drive accepts bare letter colon");
            ok(PlatformHealth.ParseSystemDrive("", null) == null && PlatformHealth.ParseSystemDrive("D", null) == null
                && PlatformHealth.ParseSystemDrive(null, null) == null, "system drive rejects missing or malformed values");

            check = PlatformHealth.ParseSecureBoot(0);
            ok(check.Level == "关注" && check.Text.Contains("未开启"), "Secure Boot off needs attention");
            check = PlatformHealth.ParseSecureBoot(2);
            ok(check.Level == "未知" && !check.Text.Contains("未开启"), "Secure Boot unknown status");
            check = PlatformHealth.ParseSecureBoot(null);
            ok(check.Level == "未知" && !check.Text.Contains("未开启"), "Secure Boot missing value unknown");
            check = PlatformHealth.ParseSecureBoot("0");
            ok(check.Level == "未知" && !check.Text.Contains("未开启"), "Secure Boot invalid string value unknown");
            check = PlatformHealth.ParseSecureBoot(true);
            ok(check.Level == "未知", "Secure Boot invalid bool value unknown");
            check = PlatformHealth.ParseSecureBoot((uint)1);
            ok(check.Level == "正常", "Secure Boot unsigned value accepted");
            check = PlatformHealth.ParseSecureBoot((long)0);
            ok(check.Level == "关注", "Secure Boot long value accepted");

            check = PlatformHealth.ParseTpm(true, false);
            ok(check.Level == "关注" && check.Text.Contains("快照") && check.Text.Contains("未启用或未激活"),
                "TPM not activated needs attention");
            check = PlatformHealth.ParseTpm(false, true);
            ok(check.Level == "关注" && check.Text.Contains("未启用或未激活"), "TPM disabled needs attention");
            check = PlatformHealth.ParseTpm(false, false);
            ok(check.Level == "关注", "TPM disabled and not activated needs attention");
            check = PlatformHealth.ParseTpm(null, true);
            ok(check.Level == "未知" && !check.Text.Contains("未启用或未激活"), "TPM missing enabled value unknown");
            check = PlatformHealth.ParseTpm(true, null);
            ok(check.Level == "未知" && !check.Text.Contains("未启用或未激活"), "TPM missing activated value unknown");
            check = PlatformHealth.ParseTpm(null, null);
            ok(check.Level == "未知" && check.Text.Contains("快照"), "TPM query failure unknown");
            check = PlatformHealth.ParseTpm("true", true);
            ok(check.Level == "未知", "TPM invalid enabled type unknown");
            check = PlatformHealth.ParseTpm(true, 1);
            ok(check.Level == "未知", "TPM invalid activated type unknown");

            check = PlatformHealth.ParseUac(0);
            ok(check.Level == "关注" && check.Text.Contains("本地策略") && check.Text.Contains("已禁用"),
                "UAC disabled needs attention");
            check = PlatformHealth.ParseUac(2);
            ok(check.Level == "未知" && !check.Text.Contains("已禁用"), "UAC unrecognized value unknown");
            check = PlatformHealth.ParseUac(-1);
            ok(check.Level == "未知" && !check.Text.Contains("已禁用"), "UAC negative value unknown");
            check = PlatformHealth.ParseUac(null);
            ok(check.Level == "未知" && !check.Text.Contains("已禁用"), "UAC missing value unknown");
            check = PlatformHealth.ParseUac("1");
            ok(check.Level == "未知" && !check.Text.Contains("已禁用"), "UAC invalid string value unknown");
            check = PlatformHealth.ParseUac(true);
            ok(check.Level == "未知", "UAC invalid bool value unknown");
            check = PlatformHealth.ParseUac(1.0);
            ok(check.Level == "未知", "UAC fractional value unknown");
            check = PlatformHealth.ParseUac((uint)1);
            ok(check.Level == "正常", "UAC unsigned value accepted");
        }
    }
}
