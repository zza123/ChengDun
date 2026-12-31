using System;
using System.Management;
using Microsoft.Win32;

namespace ChengDun {
    internal static class PlatformHealth {
        const string BitLockerAction="请在控制面板的 BitLocker 设置中核对保护状态，并确认恢复密钥已备份。";
        const string SecureBootAction="请在系统信息中核对安全启动状态。权限不足时可能无法取得结果。";
        const string TpmAction="本次查询的快照不代表持续监测结果。请在 Windows 安全中心核对 TPM 当前状态。";
        const string UacAction="本地策略不代表每次提权的实际提示行为。请在控制面板核对用户账户控制设置。";

        static bool TryBool(object value,out bool result) {
            result=false;
            if(!(value is bool)) return false;
            result=(bool)value;return true;
        }
        static bool TryInt(object value,out int result) {
            result=0;
            if(value is int) { result=(int)value;return true; }
            if(value is uint) { uint v=(uint)value;if(v>(uint)int.MaxValue) return false;result=(int)v;return true; }
            if(value is short) { result=(short)value;return true; }
            if(value is ushort) { result=(ushort)value;return true; }
            if(value is byte) { result=(byte)value;return true; }
            if(value is sbyte) { result=(sbyte)value;return true; }
            if(value is long) { long v=(long)value;if(v<int.MinValue || v>int.MaxValue) return false;result=(int)v;return true; }
            if(value is ulong) { ulong v=(ulong)value;if(v>(ulong)int.MaxValue) return false;result=(int)v;return true; }
            return false;
        }
        internal static string ParseSystemDrive(string systemDrive,string systemDirectory) {
            string value=!string.IsNullOrEmpty(systemDrive)?systemDrive:systemDirectory;
            if(string.IsNullOrEmpty(value)) return null;
            value=value.Trim();
            if(value.Length<2 || !char.IsLetter(value[0]) || value[1]!=':') return null;
            return char.ToUpperInvariant(value[0])+":";
        }
        internal static Check ParseBitLocker(string drive,object protectionStatus) {
            if(string.IsNullOrEmpty(drive))
                return new Check("系统盘 BitLocker","未知","未取得系统盘盘符，无法确认 BitLocker 保护状态",BitLockerAction);
            int status;
            if(!TryInt(protectionStatus,out status))
                return new Check("系统盘 BitLocker","未知","未取得系统盘 "+drive+" 的 BitLocker 保护状态",BitLockerAction);
            if(status==1)
                return new Check("系统盘 BitLocker","正常","系统盘 "+drive+" 的 BitLocker 保护已开启",BitLockerAction);
            if(status==0)
                return new Check("系统盘 BitLocker","关注","系统盘 "+drive+" 的 BitLocker 保护未开启",BitLockerAction);
            if(status==2)
                return new Check("系统盘 BitLocker","未知","系统盘 "+drive+" 的 BitLocker 保护状态未知",BitLockerAction);
            return new Check("系统盘 BitLocker","未知","系统盘 "+drive+" 的 BitLocker 保护状态值无法识别",BitLockerAction);
        }
        internal static Check ParseSecureBoot(object enabled) {
            int value;
            if(!TryInt(enabled,out value))
                return new Check("安全启动","未知","未取得安全启动状态",SecureBootAction);
            if(value==1)
                return new Check("安全启动","正常","UEFI 安全启动已开启",SecureBootAction);
            if(value==0)
                return new Check("安全启动","关注","UEFI 安全启动未开启",SecureBootAction);
            return new Check("安全启动","未知","安全启动状态值无法识别",SecureBootAction);
        }
        internal static Check ParseTpm(object enabledInitial,object activatedInitial) {
            bool enabled,activated;
            if(!TryBool(enabledInitial,out enabled) || !TryBool(activatedInitial,out activated))
                return new Check("TPM","未知","未取得 TPM 状态快照",TpmAction);
            if(enabled && activated)
                return new Check("TPM","正常","TPM 状态快照显示已启用、已激活",TpmAction);
            return new Check("TPM","关注","TPM 状态快照显示未启用或未激活",TpmAction);
        }
        internal static Check ParseUac(object enableLua) {
            int value;
            if(!TryInt(enableLua,out value))
                return new Check("UAC","未知","未取得 UAC 本地策略配置",UacAction);
            if(value==1)
                return new Check("UAC","正常","本地策略显示 UAC 已启用（不代表实际提权提示行为）",UacAction);
            if(value==0)
                return new Check("UAC","关注","本地策略显示 UAC 已禁用",UacAction);
            return new Check("UAC","未知","UAC 本地策略值无法识别",UacAction);
        }
        static object SafeField(ManagementObject row,string name) {
            if(row==null) return null;
            try { return row[name]; } catch(Exception) { return null; }
        }
        static Check QueryFirst(string scope,string query,Func<ManagementObject,Check> parse) {
            try {
                var options=new EnumerationOptions {Timeout=TimeSpan.FromSeconds(5)};
                using(var searcher=new ManagementObjectSearcher(scope,query,options))
                using(var result=searcher.Get())
                    foreach(ManagementObject row in result) using(row)
                        return parse(row);
            } catch(Exception) {}
            return parse(null);
        }
        static Check ReadBitLocker() {
            string drive=ParseSystemDrive(Environment.GetEnvironmentVariable("SystemDrive"),Environment.SystemDirectory);
            if(drive==null) return ParseBitLocker(null,null);
            return QueryFirst(@"root\CIMV2\Security\MicrosoftVolumeEncryption",
                "SELECT ProtectionStatus FROM Win32_EncryptableVolume WHERE DriveLetter='"+drive+"'",
                delegate(ManagementObject row) { return ParseBitLocker(drive,SafeField(row,"ProtectionStatus")); });
        }
        static Check ReadSecureBoot() {
            try {
                using(var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State",false)) {
                    object value=key==null?null:key.GetValue("UEFISecureBootEnabled",null,RegistryValueOptions.DoNotExpandEnvironmentNames);
                    return ParseSecureBoot(value);
                }
            } catch(Exception) { return ParseSecureBoot(null); }
        }
        static Check ReadTpm() {
            return QueryFirst(@"root\CIMV2\Security\MicrosoftTpm",
                "SELECT IsEnabled_InitialValue, IsActivated_InitialValue FROM Win32_Tpm",
                delegate(ManagementObject row) {
                    return ParseTpm(SafeField(row,"IsEnabled_InitialValue"),SafeField(row,"IsActivated_InitialValue"));
                });
        }
        static Check ReadUac() {
            try {
                using(var key=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System",false)) {
                    object value=key==null?null:key.GetValue("EnableLUA",null,RegistryValueOptions.DoNotExpandEnvironmentNames);
                    return ParseUac(value);
                }
            } catch(Exception) { return ParseUac(null); }
        }
        public static Check[] Scan() {
            return new[] { ReadBitLocker(), ReadSecureBoot(), ReadTpm(), ReadUac() };
        }
    }
}
