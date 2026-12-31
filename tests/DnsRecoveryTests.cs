using System;
using System.IO;

namespace ChengDun {
    public static class DnsRecoveryTests {
        sealed class MockDnsStore : IDnsStore {
            public string Backup, Four = "", Six = "2001:db8::53";
            public bool FailSet4, FailSet6, IgnoreSet4, IgnoreSet6;
            public int Removes, SetCalls, Writes, Writes4, Writes6;

            public string Load(Guid id) { return Backup; }
            public void Save(Guid id, string state) { Backup = state; }
            public void Remove(Guid id) { Removes++; Backup = null; }
            public string Read(Guid id, bool v6) { return v6 ? Six : Four; }
            public void Set(Guid id, bool v6, string list) {
                SetCalls++;
                if ((v6 && FailSet6) || (!v6 && FailSet4)) throw new IOException("Injected write failure");
                Writes++;
                if (v6) {
                    Writes6++;
                    if (!IgnoreSet6) Six = list;
                } else {
                    Writes4++;
                    if (!IgnoreSet4) Four = list;
                }
            }
        }

        static bool Fails(Action action) {
            try { action(); return false; } catch { return true; }
        }

        static Adapter Nic(bool v4, bool v6) {
            return new Adapter { Id = Guid.NewGuid(), Name = "Synthetic", Dns = new string[0], Active = true, V4 = v4, V6 = v6, Backup = true };
        }

        static MockDnsStore Store(string backup, string four, string six) {
            return new MockDnsStore { Backup = backup, Four = four, Six = six };
        }

        public static void Run(Action<bool,string> ok) {
            if (ok == null) throw new ArgumentNullException("ok");
            const string orig4 = "192.0.2.53";
            const string orig6 = "2001:db8::53";
            const string drift4 = "198.51.100.53";
            const string drift6 = "2001:db8::99";
            const string other4 = "203.0.113.53";
            const string other6 = "2001:db8::66";
            string both = "1|" + orig4 + "|" + orig6;
            var nic = Nic(true, true);
            bool failed;
            MockDnsStore store;

            // A backed-up family may currently hold only its original value or Quad9.
            // Drift in either family rejects the whole restore before any write.
            store = Store(both, drift4, Quad9.Secure6);
            failed = Fails(() => Quad9.Change(store, nic, true));
            ok(failed && store.SetCalls == 0 && store.Writes == 0 && store.Removes == 0 && store.Backup == both
                && store.Four == drift4 && store.Six == Quad9.Secure6,
                "restore rejects IPv4 drift with zero writes and keeps backup");

            store = Store(both, Quad9.Secure4, drift6);
            failed = Fails(() => Quad9.Change(store, nic, true));
            ok(failed && store.SetCalls == 0 && store.Writes == 0 && store.Removes == 0 && store.Backup == both
                && store.Four == Quad9.Secure4 && store.Six == drift6,
                "restore rejects IPv6 drift with zero writes and keeps backup");

            store = Store("1||" + orig6, drift4, Quad9.Secure6);
            failed = Fails(() => Quad9.Change(store, nic, true));
            ok(failed && store.SetCalls == 0 && store.Removes == 0 && store.Backup == "1||" + orig6
                && store.Four == drift4 && store.Six == Quad9.Secure6,
                "automatic original does not accept a changed static value");

            store = Store(both, "", Quad9.Secure6);
            failed = Fails(() => Quad9.Change(store, nic, true));
            ok(failed && store.SetCalls == 0 && store.Removes == 0 && store.Backup == both
                && store.Four == "" && store.Six == Quad9.Secure6,
                "automatic current value is drift when original was static");

            // Every backed-up family already matches its original: no writes, backup cleared.
            store = Store("1||" + orig6, "", orig6);
            Quad9.Change(store, nic, true);
            ok(store.SetCalls == 0 && store.Writes == 0 && store.Removes == 1 && store.Backup == null
                && store.Four == "" && store.Six == orig6,
                "restore clears backup with zero writes when all values are original");

            // One family already restored, the other still at Quad9: only the latter is written.
            store = Store(both, orig4, Quad9.Secure6);
            Quad9.Change(store, nic, true);
            ok(store.Writes4 == 0 && store.Writes6 == 1 && store.Four == orig4 && store.Six == orig6
                && store.Removes == 1 && store.Backup == null,
                "restore skips the original family and writes only the Quad9 family");

            // Partial failure keeps the backup; clearing the fault allows a retry.
            store = Store(both, Quad9.Secure4, Quad9.Secure6);
            store.FailSet4 = true;
            failed = Fails(() => Quad9.Change(store, nic, true));
            ok(failed && store.Four == Quad9.Secure4 && store.Six == orig6 && store.Backup == both
                && store.Removes == 0, "IPv4 error keeps backup while IPv6 recovers");
            store.FailSet4 = false;
            store.IgnoreSet4 = true;
            failed = Fails(() => Quad9.Change(store, nic, true));
            ok(failed && store.Four == Quad9.Secure4 && store.Writes6 == 1 && store.Backup == both
                && store.Removes == 0, "IPv4 silent failure detected without rewriting IPv6");
            store.IgnoreSet4 = false;
            Quad9.Change(store, nic, true);
            ok(store.Four == orig4 && store.Six == orig6 && store.Writes6 == 1 && store.Backup == null,
                "IPv4 retry verified before backup cleanup");

            store = Store(both, orig4, Quad9.Secure6);
            store.FailSet6 = true;
            failed = Fails(() => Quad9.Change(store, nic, true));
            ok(failed && store.Writes4 == 0 && store.Six == Quad9.Secure6 && store.Removes == 0
                && store.Backup == both,
                "partial restore failure keeps backup");
            store.FailSet6 = false;
            Quad9.Change(store, nic, true);
            ok(store.Writes4 == 0 && store.Writes6 == 1 && store.Four == orig4 && store.Six == orig6
                && store.Removes == 1 && store.Backup == null,
                "retry completes the remaining family and clears backup");

            store = Store(both, Quad9.Secure4, Quad9.Secure6);
            store.FailSet6 = true;
            failed = Fails(() => Quad9.Change(store, nic, true));
            ok(failed && store.Six == Quad9.Secure6 && store.Removes == 0 && store.Backup == both,
                "restore failure from Quad9 state keeps backup");
            store.FailSet6 = false;
            Quad9.Change(store, nic, true);
            ok(store.Four == orig4 && store.Six == orig6 && store.Removes == 1 && store.Backup == null,
                "retry from failing Quad9 write restores both families");

            store = Store(both, Quad9.Secure4, Quad9.Secure6);
            store.IgnoreSet6 = true;
            failed = Fails(() => Quad9.Change(store, nic, true));
            ok(failed && store.Six == Quad9.Secure6 && store.Removes == 0 && store.Backup == both,
                "unverified restore write keeps backup");
            store.IgnoreSet6 = false;
            Quad9.Change(store, nic, true);
            ok(store.Four == orig4 && store.Six == orig6 && store.Removes == 1 && store.Backup == null,
                "retry after unverified write finishes restore");

            // Families absent from the backup are ignored even if their current value looks foreign.
            string only4 = "1|" + orig4 + "|-";
            store = Store(only4, Quad9.Secure4, other6);
            Quad9.Change(store, nic, true);
            ok(store.Writes4 == 1 && store.Writes6 == 0 && store.Four == orig4 && store.Six == other6
                && store.Removes == 1 && store.Backup == null,
                "restore ignores IPv6 family not taken over by backup");

            string only6 = "1|-|" + orig6;
            store = Store(only6, other4, Quad9.Secure6);
            Quad9.Change(store, nic, true);
            ok(store.Writes4 == 0 && store.Writes6 == 1 && store.Four == other4 && store.Six == orig6
                && store.Removes == 1 && store.Backup == null,
                "restore ignores IPv4 family not taken over by backup");

            // IPv6-only stack, both static and automatic originals.
            var nic6 = Nic(false, true);
            store = Store(only6, other4, Quad9.Secure6);
            Quad9.Change(store, nic6, true);
            ok(store.Writes4 == 0 && store.Writes6 == 1 && store.Four == other4 && store.Six == orig6
                && store.Removes == 1 && store.Backup == null,
                "IPv6-only stack restores IPv6 and leaves IPv4 untouched");

            store = Store("1|-|", "", Quad9.Secure6);
            Quad9.Change(store, nic6, true);
            ok(store.Writes4 == 0 && store.Writes6 == 1 && store.Four == "" && store.Six == ""
                && store.Removes == 1 && store.Backup == null,
                "IPv6-only automatic original restored verbatim");

            store = Store(only6, other4, orig6);
            Quad9.Change(store, nic6, true);
            ok(store.SetCalls == 0 && store.Removes == 1 && store.Four == other4 && store.Six == orig6
                && store.Backup == null,
                "IPv6-only original clears backup with zero writes");

            // Corrupted backups are rejected before any write and retained for inspection.
            string[] bad = new[] {
                "1|bad|-",
                "1|-|-",
                "garbage",
                "2|" + orig4 + "|-",
                "1|" + orig6 + "|-",
                "1|" + orig4 + "|" + orig4
            };
            foreach (string state in bad) {
                store = Store(state, Quad9.Secure4, Quad9.Secure6);
                failed = Fails(() => Quad9.Change(store, nic, true));
                ok(failed && store.SetCalls == 0 && store.Writes == 0 && store.Removes == 0
                    && store.Backup == state && store.Four == Quad9.Secure4 && store.Six == Quad9.Secure6,
                    "corrupted backup rejected and kept: " + state);
            }

            store = Store(null, Quad9.Secure4, Quad9.Secure6);
            failed = Fails(() => Quad9.Change(store, nic, true));
            ok(failed && store.SetCalls == 0 && store.Writes == 0 && store.Removes == 0 && store.Backup == null
                && store.Four == Quad9.Secure4 && store.Six == Quad9.Secure6,
                "restore without backup rejected with zero writes");
        }
    }
}
