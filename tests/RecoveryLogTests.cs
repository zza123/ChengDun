using System;
using System.IO;

namespace ChengDun {
    internal static class RecoveryLogTests {
        static bool Empty(string root) {
            return !Directory.Exists(root) || Directory.GetFiles(root, "*", SearchOption.AllDirectories).Length == 0;
        }
        static bool Rejects(Action action) {
            try { action(); return false; }
            catch (ArgumentException) { return true; }
            catch { return false; }
        }
        static bool Conflict(Action action) {
            try { action(); return false; }
            catch (IOException) { return true; }
            catch { return false; }
        }
        internal static void Run(Action<bool, string> ok) {
            DateTime today = DateTime.Today;
            string root = Path.GetFullPath(Path.Combine("build", "recovery-log-test-" + Guid.NewGuid().ToString("N")));
            try {
                var log = new RecoveryLog(root);
                log.Load();
                ok(log.Backup == null && log.Drill == null && Empty(root), "empty load creates no file");
                ok(Rejects(() => log.Save(today.AddDays(1), null, today)), "future backup date rejected");
                ok(Rejects(() => log.Save(null, today.AddDays(1), today)), "future drill date rejected");
                ok(Rejects(() => log.Save(null, null, today)), "empty dates rejected");
                ok(log.Backup == null && log.Drill == null && Empty(root), "rejected dates are not persisted");
                log.Save(today.AddDays(-4), today.AddDays(-2), today);
                ok(log.Backup == today.AddDays(-4) && log.Drill == today.AddDays(-2), "save updates current dates");
                var loaded = new RecoveryLog(root);
                loaded.Load();
                ok(loaded.Backup == today.AddDays(-4) && loaded.Drill == today.AddDays(-2), "saved dates reload");
                var a = new RecoveryLog(root);
                var b = new RecoveryLog(root);
                a.Load();
                b.Load();
                a.Save(today.AddDays(-3), today.AddDays(-1), today);
                ok(Conflict(() => b.Save(today.AddDays(-5), today.AddDays(-4), today)), "stale save throws IOException");
                var afterSave = new RecoveryLog(root);
                afterSave.Load();
                ok(afterSave.Backup == today.AddDays(-3) && afterSave.Drill == today.AddDays(-1), "stale save preserves newer record");
                ok(Conflict(() => b.Delete()), "stale delete throws IOException");
                var afterDelete = new RecoveryLog(root);
                afterDelete.Load();
                ok(afterDelete.Backup == today.AddDays(-3) && afterDelete.Drill == today.AddDays(-1), "stale delete preserves newer record");
                a.Delete();
                var cleared = new RecoveryLog(root);
                cleared.Load();
                ok(cleared.Backup == null && cleared.Drill == null && Empty(root), "delete clears saved record and files");
            } finally {
                try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
            }
        }
    }
}
