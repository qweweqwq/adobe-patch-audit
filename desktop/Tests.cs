using System;
using System.IO;
using System.Linq;

namespace PatchAudit
{
    internal class Tests
    {
        static int passed;
        static void Verify(bool ok, string label)
        {
            if (!ok) throw new Exception(label);
            Console.WriteLine("PASS  " + label);
            passed++;
        }
        static bool Blocked(Action operation)
        {
            try { operation(); return false; }
            catch (IOException) { return true; }
            catch (InvalidDataException) { return true; }
            catch (UnauthorizedAccessException) { return true; }
        }

        static void Main()
        {
            string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),
                "AuditTests-" + Guid.NewGuid().ToString("N"))).FullName;
            try { Exercise(folder); }
            finally { Directory.Delete(folder, true); }
            Console.WriteLine(passed + " tests passed");
        }

        static void Exercise(string folder)
        {
            Store store = new Store(Path.Combine(folder, "Vault"));
            string p = Path.Combine(folder, "draft 一.txt");
            File.WriteAllText(p, "abc");
            var view = store.Inspect(p);
            Verify(view.Current.Digest == "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad" &&
                view.Copies.Count == 0 && !Directory.Exists(Path.Combine(folder, "Vault")), "read-only SHA-256 scan");
            Record first = store.Backup(view);
            Record second = store.Backup(view);
            Verify(first.Source != second.Source && File.ReadAllText(first.Source) == "abc", "immutable, distinct versions");
            Verify(store.Library().Single() == p, "library deduplicates paths");
            File.WriteAllText(p, "new");
            Verify(Blocked(() => store.Backup(view)), "stale backup request");
            view = store.Inspect(p);
            var chosen = view.Copies.First();
            store.Restore(view, chosen);
            view = store.Inspect(p);
            Verify(File.ReadAllText(p) == "abc" && view.Copies.Count == 3 &&
                File.ReadAllText(view.Copies.Single(c => c.Automatic).Source) == "new", "restore plus safety copy");
            store.Restore(view, view.Copies.Single(c => c.Automatic));
            Verify(File.ReadAllText(p) == "new", "restore the previous state");
            File.Delete(p);
            view = store.Inspect(p);
            store.Restore(view, view.Copies.First(c => c.Digest == first.Digest));
            Verify(File.ReadAllText(p) == "abc", "recover missing file");
            view = store.Inspect(p);
            var damaged = view.Copies.First(c => c.Source == first.Source);
            File.WriteAllText(first.Source, "bad");
            Verify(Blocked(() => store.Restore(view, damaged)) && File.ReadAllText(p) == "abc",
                "tamper after inspection");
            Verify(store.Inspect(p).Copies.Single(c => c.Source == first.Source).Damaged, "damaged backup flagged");
            File.WriteAllText(p + ".bak", "old");
            File.WriteAllText(p + ".1.0.2.3.bak", "other");
            File.WriteAllText(p + ".1.2.bak", "ignore");
            view = store.Inspect(p);
            Verify(view.Copies.Count(c => c.Legacy) == 2, "both CLI backup naming conventions");
            Verify(Store.LegacyTarget(p + ".1.2.3.4.bak") == p && Store.LegacyTarget(p + ".bak") == p &&
                Store.LegacyTarget(p) == null, "infer the original name when dropping legacy backups");
            var old = view.Copies.Single(c => c.Source == p + ".bak");
            using (var locked = File.Open(p, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Verify(Blocked(() => store.Restore(view, old)), "exclusive lock prevents writes");
            File.WriteAllText(p, "different");
            Verify(Blocked(() => store.Restore(view, old)) && File.ReadAllText(p) == "different", "stale restore request");
            view = store.Inspect(p);
            store.Restore(view, view.Copies.Single(c => c.Source == p + ".bak"));
            Verify(File.ReadAllText(p) == "old" && File.ReadAllText(p + ".bak") == "old", "legacy copy left intact");
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(first.Source), "record.json"), "invalid");
            Verify(store.Inspect(p).Unreadable == 1, "malformed metadata isolated");
            string other = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "separate")).FullName, Path.GetFileName(p));
            File.WriteAllText(other, "");
            var empty = store.Inspect(other);
            store.Backup(empty);
            Verify(store.Inspect(other).Copies.Single().Length == 0, "same name different folder and zero-byte file");
            Verify(Blocked(() => store.Inspect(second.Source)), "vault files cannot become targets");
            Verify(Blocked(() => store.Inspect(p + ":stream")), "alternate streams rejected");
            string bin = Path.Combine(folder, "sample.exe");
            File.WriteAllText(bin, "unsigned data");
            var unsigned = store.Backup(store.Inspect(bin));
            Verify(!unsigned.Restorable && !store.Inspect(bin).Copies.Single().Restorable, "unverified executable restore refused");
            Verify(!Directory.EnumerateFiles(folder, ".audit-*").Any(), "no stray restore files");
            File.Delete(p);
            var lost = store.Inspect(p);
            store.Restore(lost, lost.Copies.Single(c => c.Source == p + ".1.0.2.3.bak"));
            Verify(File.ReadAllText(p) == "other", "recover missing target from old versioned backup");
        }
    }
}
