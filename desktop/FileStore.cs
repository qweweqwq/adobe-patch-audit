using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace PatchAudit
{
    internal static class Signature
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct FileInfo
        {
            public uint Size;
            public IntPtr Name, Handle, Subject;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TrustData
        {
            public uint Size;
            public IntPtr Callback, Client;
            public uint UI, Revocation, Choice;
            public IntPtr File;
            public uint Action;
            public IntPtr State, URL;
            public uint Flags, Context;
            public IntPtr Settings;
        }

        [DllImport("wintrust.dll", ExactSpelling = true)]
        private static extern uint WinVerifyTrust(IntPtr window, ref Guid policy, ref TrustData data);

        // WTD_UI_NONE, WTD_CHOICE_FILE, WTD_STATEACTION_IGNORE and cache-only lookups.
        // The handle stays open and denies writers during hashing and signature verification.
        public static uint Check(string path, FileStream input)
        {
            Guid policy = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
            FileInfo info = new FileInfo { Size = (uint)Marshal.SizeOf(typeof(FileInfo)) };
            TrustData data = new TrustData { Size = (uint)Marshal.SizeOf(typeof(TrustData)),
                UI = 2, Choice = 1, Flags = 0x1000 };
            try
            {
                info.Handle = input.SafeFileHandle.DangerousGetHandle();
                info.Name = Marshal.StringToHGlobalUni(path);
                data.File = Marshal.AllocHGlobal((int)info.Size);
                Marshal.StructureToPtr(info, data.File, false);
                return WinVerifyTrust(new IntPtr(-1), ref policy, ref data);
            }
            finally
            {
                GC.KeepAlive(input);
                Marshal.FreeHGlobal(data.File);
                Marshal.FreeHGlobal(info.Name);
            }
        }
    }

    [DataContract]
    internal sealed class Record
    {
        [DataMember] public string Target;
        [DataMember] public string Digest;
        [DataMember] public long Length;
        [DataMember] public long UtcTicks;
        [DataMember] public bool Automatic;
        public DateTime Date { get { return new DateTime(UtcTicks, DateTimeKind.Utc).ToLocalTime(); } }
        public string Source;
        public bool Legacy;
        public bool Damaged;
        public bool RequiresTrust;
        public uint Trust;
        public bool Restorable { get { return !Damaged && (!RequiresTrust || Trust == 0); } }
    }

    internal sealed class Inspection
    {
        public string Target;
        public Record Current;
        public List<Record> Copies = new List<Record>();
        public int Unreadable;
    }

    internal sealed class Store
    {
        private readonly string root;
        private const int Block = 256 * 1024;
        private const string Meta = "record.json";
        private const string Payload = "content.bin";
        private static readonly StringComparison PathCase = StringComparison.OrdinalIgnoreCase;

        public Store(string folder)
        {
            root = LocalPath(folder).TrimEnd('\\');
        }

        private static string LocalPath(string path)
        {
            if (String.IsNullOrWhiteSpace(path)) throw new IOException("Empty path.");
            if (path.Length > 2 && path.IndexOf(':', 2) >= 0)
                throw new IOException("Alternate data streams are unsupported.");
            string full = Path.GetFullPath(path);
            if (!Regex.IsMatch(full, @"^[a-zA-Z]:\\") || full.IndexOf(':', 2) >= 0 ||
                new DriveInfo(Path.GetPathRoot(full)).DriveType == DriveType.Network ||
                Regex.IsMatch(full, @"[\x00-\x1F\u202A-\u202E\u2066-\u2069]"))
                throw new IOException("Use a regular local path.");
            CheckLinks(full);
            return full;
        }

        // Avoid following junctions and symbolic links in either the destination or the vault.
        private static void CheckLinks(string path)
        {
            for (string p = path; !String.IsNullOrEmpty(p); p = Path.GetDirectoryName(p))
            {
                try
                {
                    if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("Linked paths are unsupported.");
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }
        }

        private string Target(string path)
        {
            string target = LocalPath(path);
            if (target.StartsWith(root + "\\", PathCase) || Directory.Exists(target))
                throw new IOException("Choose the original file outside the backup store.");
            return target;
        }

        public static string LegacyTarget(string path)
        {
            string file = Path.GetFileName(path);
            var match = Regex.Match(file, @"^(.+?)(?:\.\d+\.\d+\.\d+\.\d+)?\.bak\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!match.Success) return null;
            string original = match.Groups[1].Value;
            if (original.EndsWith(".") || original.EndsWith(" ")) return null;
            return Path.Combine(Path.GetDirectoryName(path) ?? "", original);
        }

        private static string Hex(byte[] bytes)
        {
            return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
        }

        private string Bucket(string target)
        {
            using (var sha = SHA256.Create())
                return Path.Combine(root, Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(target.ToUpperInvariant()))).Substring(0, 32));
        }

        private static bool NeedsSignature(string target, FileStream stream)
        {
            bool executable = stream.ReadByte() == 0x4D && stream.ReadByte() == 0x5A;
            stream.Position = 0;
            return executable || Regex.IsMatch(Path.GetExtension(target),
                @"^\.(exe|dll|sys|ocx|cpl|scr|com|msi|msp|drv|ps1|bat|cmd|vbs|js|hta|lnk)$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        private static FileStream Open(string path)
        {
            CheckLinks(path);
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, Block, FileOptions.SequentialScan);
        }

        private static Record Read(string source, string target)
        {
            using (var data = Open(source))
            using (var sha = SHA256.Create())
            {
                bool signedType = NeedsSignature(target, data);
                string digest = Hex(sha.ComputeHash(data));
                return new Record {
                    Target = target, Source = source, Length = data.Length, Digest = digest,
                    UtcTicks = File.GetLastWriteTimeUtc(source).Ticks, RequiresTrust = signedType,
                    Trust = signedType ? Signature.Check(source, data) : UInt32.MaxValue
                };
            }
        }

        private static void CopyNew(FileStream input, string path)
        {
            using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, Block, FileOptions.SequentialScan))
            {
                try
                {
                    input.Position = 0;
                    input.CopyTo(output, Block);
                    output.Flush(true);
                }
                catch
                {
                    output.Dispose();
                    TryRemove(path);
                    throw;
                }
            }
        }

        private static Record Metadata(string directory)
        {
            using (var input = Open(Path.Combine(directory, Meta)))
            {
                if (input.Length > 32768) throw new InvalidDataException();
                var record = (Record)new DataContractJsonSerializer(typeof(Record)).ReadObject(input);
                if (record == null || String.IsNullOrWhiteSpace(record.Target) || record.Length < 0 ||
                    record.UtcTicks <= 0 || record.UtcTicks > DateTime.MaxValue.Ticks ||
                    record.Digest == null || !Regex.IsMatch(record.Digest, @"\A[a-f0-9]{64}\z"))
                    throw new InvalidDataException();
                record.Source = Path.Combine(directory, Payload);
                return record;
            }
        }

        private static bool FileProblem(Exception e)
        {
            return e is IOException || e is UnauthorizedAccessException || e is SerializationException ||
                e is System.Xml.XmlException || e is InvalidDataException || e is ArgumentException ||
                e is NotSupportedException || e is System.Security.SecurityException;
        }

        public List<string> Library()
        {
            var latest = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            CheckLinks(root);
            if (!Directory.Exists(root)) return new List<string>();
            foreach (var bucket in Directory.EnumerateDirectories(root))
            {
                try
                {
                    CheckLinks(bucket);
                    foreach (var dir in Directory.EnumerateDirectories(bucket, "v-*"))
                    {
                        try
                        {
                            var r = Metadata(dir);
                            // A manifest is not authority to write to an arbitrary destination.
                            if (r.Target.IndexOfAny(Path.GetInvalidPathChars()) >= 0 ||
                                !Regex.IsMatch(r.Target, @"^[a-zA-Z]:\\") ||
                                !String.Equals(Bucket(r.Target), bucket, PathCase)) continue;
                            long prev;
                            if (!latest.TryGetValue(r.Target, out prev) || r.UtcTicks > prev)
                                latest[r.Target] = r.UtcTicks;
                        }
                        catch (Exception e) { if (!FileProblem(e)) throw; }
                    }
                }
                catch (Exception e) { if (!FileProblem(e)) throw; }
            }
            return latest.OrderByDescending(x => x.Value).Select(x => x.Key).ToList();
        }

        public Inspection Inspect(string path)
        {
            string target = Target(path);
            var result = new Inspection { Target = target };
            try { result.Current = Read(target, target); }
            catch (FileNotFoundException) { }
            string bucket = Bucket(target);
            CheckLinks(bucket);
            if (Directory.Exists(bucket))
            {
                foreach (string dir in Directory.EnumerateDirectories(bucket, "v-*"))
                {
                    Record saved = null;
                    try
                    {
                        saved = Metadata(dir);
                        if (!String.Equals(target, saved.Target, PathCase)) { result.Unreadable++; continue; }
                        var actual = Read(saved.Source, target);
                        saved.Damaged = actual.Digest != saved.Digest || actual.Length != saved.Length;
                        saved.Trust = actual.Trust;
                        saved.RequiresTrust = actual.RequiresTrust;
                        result.Copies.Add(saved);
                    }
                    catch (Exception e)
                    {
                        if (!FileProblem(e)) throw;
                        if (saved == null) result.Unreadable++;
                        else { saved.Damaged = true; result.Copies.Add(saved); }
                    }
                }
            }

            string name = Path.GetFileName(target);
            var legacy = new Regex("^" + Regex.Escape(name) + @"(?:\.\d+\.\d+\.\d+\.\d+)?\.bak\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            foreach (string p in Directory.EnumerateFiles(Path.GetDirectoryName(target), "*.bak"))
            {
                if (!legacy.IsMatch(Path.GetFileName(p))) continue;
                try
                {
                    var item = Read(p, target);
                    item.Legacy = true;
                    result.Copies.Add(item);
                }
                catch (Exception e) { if (!FileProblem(e)) throw; result.Unreadable++; }
            }
            result.Copies.Sort((a, b) => b.UtcTicks.CompareTo(a.UtcTicks));
            if (result.Current == null && result.Copies.Count == 0) throw new FileNotFoundException();
            return result;
        }


        public Record Backup(Inspection view)
        {
            if (view == null || view.Current == null) throw new InvalidOperationException();
            return Save(Target(view.Target), view.Current, false);
        }

        private Record Save(string target, Record expected, bool automatic)
        {
            string bucket = Bucket(target);
            CheckLinks(bucket);
            Directory.CreateDirectory(bucket);
            string key = Guid.NewGuid().ToString("N");
            string temp = Path.Combine(bucket, ".writing-" + key);
            string published = Path.Combine(bucket, "v-" + key);
            string content = Path.Combine(temp, Payload);
            string meta = Path.Combine(temp, Meta);
            Directory.CreateDirectory(temp);
            CheckLinks(temp);
            try
            {
                using (var source = Open(target)) CopyNew(source, content);
                var saved = Read(content, target);
                if (saved.Digest != expected.Digest || saved.Length != expected.Length)
                    throw new InvalidDataException("The file changed. Scan again.");
                saved.Automatic = automatic;
                saved.UtcTicks = DateTime.UtcNow.Ticks;
                using (var output = new FileStream(meta, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    new DataContractJsonSerializer(typeof(Record)).WriteObject(output, saved);
                    output.Flush(true);
                }
                var check = Metadata(temp);
                if (check.Digest != saved.Digest || check.Target != target) throw new InvalidDataException();
                Directory.Move(temp, published);
                saved.Source = Path.Combine(published, Payload);
                return saved;
            }
            finally
            {
                if (Directory.Exists(temp))
                {
                    TryRemove(content);
                    TryRemove(meta);
                    try { Directory.Delete(temp, false); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
            }
        }

        private static void TryRemove(string path)
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public void Restore(Inspection view, Record selected)
        {
            if (selected == null || !view.Copies.Contains(selected) || !selected.Restorable)
                throw new InvalidDataException("This backup cannot be restored.");
            // Re-enumerate from the chosen target. Never accept a destination from a record.
            var now = Inspect(view.Target);
            var copy = now.Copies.Find(r => String.Equals(r.Source, selected.Source, PathCase));
            if (copy == null || !copy.Restorable || copy.Digest != selected.Digest ||
                (view.Current == null) != (now.Current == null) ||
                (now.Current != null && now.Current.Digest != view.Current.Digest))
                throw new InvalidDataException("File or backup changed. Scan again.");
            if (now.Current != null && now.Current.Digest == copy.Digest) return;

            string target = now.Target;
            string dir = Path.GetDirectoryName(target);
            string key = ".audit-" + Guid.NewGuid().ToString("N");
            string stage = Path.Combine(dir, key + ".tmp");
            string undo = Path.Combine(dir, key + ".previous");
            bool created = false;
            try
            {
                using (var input = Open(copy.Source))
                {
                    CopyNew(input, stage);
                    created = true;
                }
                Record candidate = Read(stage, target);
                if (candidate.Digest != copy.Digest || !candidate.Restorable)
                    throw new InvalidDataException("The staged file failed verification.");

                if (now.Current != null)
                {
                    Save(target, now.Current, true);
                    if (Read(target, target).Digest != now.Current.Digest) throw new InvalidDataException();
                    File.Replace(stage, target, undo, false);
                }
                else File.Move(stage, target);  // refuses to overwrite a file created after inspection
                created = false;
                try
                {
                    if (now.Current != null && Read(undo, target).Digest != now.Current.Digest)
                        throw new InvalidDataException("Destination changed while restoring.");
                    if (Read(target, target).Digest != copy.Digest)
                        throw new InvalidDataException("Post-restore verification failed.");
                }
                catch
                {
                    // Never discard the previous bytes if rollback itself cannot finish.
                    if (File.Exists(undo)) File.Replace(undo, target, null, false);
                    throw;
                }
                if (now.Current != null) TryRemove(undo);
            }
            finally
            {
                if (created) TryRemove(stage);
            }
        }
    }
}
