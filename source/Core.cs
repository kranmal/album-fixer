using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace AlbumFixer
{
    public class Song
    {
        public string Path, Rel, Folder, Album, Artist, AlbumArtist, WantAlbum, WantArtist;
        public bool NeedsFix { get { return WantAlbum != null && (WantAlbum != Album || WantArtist != AlbumArtist); } }
    }

    public class Change { public string Album, AlbumArtist, Why; public List<Song> Songs = new List<Song>(); }

    public class ScanResult
    {
        public List<Song> Songs = new List<Song>();
        public List<Change> Changes = new List<Change>();
        public List<string> Skipped = new List<string>();
        public List<string> Mixes = new List<string>();
        public int Albums, Waiting;
    }

    public class FixResult { public int Done; public List<string> Problems = new List<string>(); }

    /// ID3v2.3 / 2.4 tag at the front of an MP3. Frames are kept as raw bytes so nothing else is altered.
    public class Tag
    {
        public byte[] Head; public List<byte[]> Frames = new List<byte[]>(); public int Length;
        static readonly Encoding Latin = Encoding.GetEncoding(28591);

        public static Tag Parse(byte[] b)
        {
            if (b.Length < 10 || b[0] != 'I' || b[1] != 'D' || b[2] != '3') throw new InvalidDataException("has no ID3 tag");
            if ((b[3] != 3 && b[3] != 4) || b[5] != 0) throw new InvalidDataException("uses a tag type this app does not edit");
            int n = b[6] << 21 | b[7] << 14 | b[8] << 7 | b[9];
            if (b.Length < 10 + n) throw new InvalidDataException("is incomplete");
            var t = new Tag { Head = b.Take(6).ToArray(), Length = 10 + n };
            int i = 10, end = 10 + n;
            while (i + 10 <= end && b[i] != 0)
            {
                long k = b[3] == 3 ? ((long)b[i + 4] << 24 | (long)b[i + 5] << 16 | (long)b[i + 6] << 8 | b[i + 7])
                                   : ((long)b[i + 4] << 21 | (long)b[i + 5] << 14 | (long)b[i + 6] << 7 | b[i + 7]);
                if (i + 10 + k > end) throw new InvalidDataException("has a damaged tag");
                var f = new byte[10 + k]; Buffer.BlockCopy(b, i, f, 0, f.Length); t.Frames.Add(f); i += f.Length;
            }
            return t;
        }

        public static Tag ReadFrom(string path)
        {
            using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var h = new byte[10]; int got = Fill(s, h, 0, 10);
                if (got < 10 || h[0] != 'I' || h[1] != 'D' || h[2] != '3') throw new InvalidDataException("has no ID3 tag");
                int n = h[6] << 21 | h[7] << 14 | h[8] << 7 | h[9];
                if (10L + n > s.Length) throw new InvalidDataException("is incomplete");
                var b = new byte[10 + n]; Buffer.BlockCopy(h, 0, b, 0, 10); Fill(s, b, 10, n);
                return Parse(b);
            }
        }
        static int Fill(Stream s, byte[] b, int at, int n)
        { int t = 0; while (t < n) { int r = s.Read(b, at + t, n - t); if (r <= 0) break; t += r; } return t; }

        static string Id(byte[] f) { return Latin.GetString(f, 0, 4); }

        public string Get(string id)
        {
            var f = Frames.FirstOrDefault(x => Id(x) == id);
            if (f == null || f.Length < 12) return "";
            if (f[9] != 0) throw new InvalidDataException("uses a tag type this app does not edit");
            string s; int n = f.Length - 11;
            switch (f[10])
            {
                case 0: s = Latin.GetString(f, 11, n); break;
                case 1:
                    if (n >= 2 && f[11] == 0xFE && f[12] == 0xFF) s = Encoding.BigEndianUnicode.GetString(f, 13, n - 2);
                    else if (n >= 2 && f[11] == 0xFF && f[12] == 0xFE) s = Encoding.Unicode.GetString(f, 13, n - 2);
                    else s = Encoding.Unicode.GetString(f, 11, n);
                    break;
                case 2: s = Encoding.BigEndianUnicode.GetString(f, 11, n); break;
                case 3: s = Encoding.UTF8.GetString(f, 11, n); break;
                default: throw new InvalidDataException("has a damaged tag");
            }
            return s.TrimEnd('\0');
        }

        public void Set(string id, string value)
        {
            byte[] text = value.All(c => c < 256)
                ? new byte[] { 0 }.Concat(Latin.GetBytes(value)).ToArray()
                : new byte[] { 1, 0xFF, 0xFE }.Concat(Encoding.Unicode.GetBytes(value)).ToArray();
            int k = text.Length; var f = new byte[10 + k];
            Latin.GetBytes(id, 0, 4, f, 0);
            if (Head[3] == 3) { f[4] = (byte)(k >> 24); f[5] = (byte)(k >> 16); f[6] = (byte)(k >> 8); f[7] = (byte)k; }
            else { f[4] = (byte)(k >> 21 & 127); f[5] = (byte)(k >> 14 & 127); f[6] = (byte)(k >> 7 & 127); f[7] = (byte)(k & 127); }
            Buffer.BlockCopy(text, 0, f, 10, k);
            int at = Frames.FindIndex(x => Id(x) == id);
            if (at < 0) at = Frames.FindIndex(x => Id(x) == "TPE1") + 1;
            Frames.RemoveAll(x => Id(x) == id);
            Frames.Insert(Math.Min(at, Frames.Count), f);
        }

        public byte[] ToBytes()
        {
            int n = Frames.Sum(f => f.Length) + 1024;
            if (n >= 1 << 28) throw new InvalidDataException("has a tag that is too large");
            var o = new byte[10 + n]; Buffer.BlockCopy(Head, 0, o, 0, 6);
            o[6] = (byte)(n >> 21 & 127); o[7] = (byte)(n >> 14 & 127); o[8] = (byte)(n >> 7 & 127); o[9] = (byte)(n & 127);
            int i = 10; foreach (var f in Frames) { Buffer.BlockCopy(f, 0, o, i, f.Length); i += f.Length; }
            return o;
        }
    }

    public class Settings
    {
        public string File, Folder = ""; public bool Auto;
        public HashSet<string> Mix = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> NotMix = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public static Settings Load(string file)
        {
            var s = new Settings { File = file };
            if (System.IO.File.Exists(file))
                foreach (var l in System.IO.File.ReadAllLines(file, Encoding.UTF8))
                {
                    int e = l.IndexOf('='); if (e < 0) continue;
                    string k = l.Substring(0, e), v = l.Substring(e + 1);
                    if (k == "folder") s.Folder = v; else if (k == "auto") s.Auto = v == "1";
                    else if (k == "mix") s.Mix.Add(v); else if (k == "notmix") s.NotMix.Add(v);
                }
            return s;
        }
        public void Save()
        {
            var l = new List<string> { "folder=" + Folder, "auto=" + (Auto ? "1" : "0") };
            l.AddRange(Mix.Select(x => "mix=" + x)); l.AddRange(NotMix.Select(x => "notmix=" + x));
            System.IO.File.WriteAllLines(File + ".new", l, Encoding.UTF8);
            if (System.IO.File.Exists(File)) System.IO.File.Replace(File + ".new", File, null);
            else System.IO.File.Move(File + ".new", File);
        }
    }

    public static class Fixer
    {
        public const string Various = "Various Artists";
        const string Temp = ".albumfixer-tmp";

        public static string MainArtist(string a)
        {
            int cut = a.Length;
            foreach (var sep in new[] { ",\u00a0", " feat. ", " ft. ", " featuring " })
            { int i = a.IndexOf(sep, StringComparison.OrdinalIgnoreCase); if (i > 0 && i < cut) cut = i; }
            return a.Substring(0, cut).Trim();
        }

        public static ScanResult Scan(string root, Settings set, int quietSeconds)
        {
            var r = new ScanResult(); root = root.TrimEnd('\\');
            foreach (var p in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                string ext = Path.GetExtension(p).ToLowerInvariant(), rel = p.Substring(root.Length + 1);
                if (ext == ".flac" || ext == ".m4a" || ext == ".ogg" || ext == ".opus" || ext == ".wav" || ext == ".wma")
                { r.Skipped.Add(rel + " is not an MP3"); continue; }
                if (ext != ".mp3") continue;
                if ((DateTime.UtcNow - File.GetLastWriteTimeUtc(p)).TotalSeconds < quietSeconds
                    && (DateTime.UtcNow - File.GetLastWriteTimeUtc(p)).TotalSeconds > -5) { r.Waiting++; continue; }
                try
                {
                    var t = Tag.ReadFrom(p); int sl = rel.IndexOf('\\');
                    var s = new Song { Path = p, Rel = rel, Folder = sl < 0 ? "" : rel.Substring(0, sl),
                        Album = t.Get("TALB"), Artist = t.Get("TPE1"), AlbumArtist = t.Get("TPE2") };
                    if (s.Album.Trim() == "" || s.Artist.Trim() == "") { r.Skipped.Add(rel + " has no album or artist name"); continue; }
                    r.Songs.Add(s);
                }
                catch (InvalidDataException e) { r.Skipped.Add(rel + " " + e.Message); }
                catch (IOException) { r.Skipped.Add(rel + " is in use"); }
                catch (UnauthorizedAccessException) { r.Skipped.Add(rel + " could not be opened"); }
            }

            var rest = new List<Song>();
            foreach (var g in r.Songs.GroupBy(s => s.Folder, StringComparer.OrdinalIgnoreCase))
            {
                if (g.Key != "" && IsMix(g.Key, g.ToList(), set))
                {
                    r.Mixes.Add(g.Key);
                    bool one = g.All(s => s.Album == g.Key) && Same(g);
                    foreach (var s in g) { s.WantAlbum = g.Key; s.WantArtist = one ? s.AlbumArtist : Various; }
                }
                else rest.AddRange(g);
            }
            foreach (var g in rest.GroupBy(s => s.Album, StringComparer.Ordinal))
            {
                bool one = Same(g);
                var by = g.GroupBy(s => MainArtist(s.Artist), StringComparer.OrdinalIgnoreCase).OrderByDescending(x => x.Count()).ToList();
                // Two real albums that share a title, such as "Greatest Hits": keep one per artist.
                bool separate = by.Count > 1 && by.All(x => x.Count() >= 4);
                string pick = by[0].Count() >= 0.75 * g.Count() ? by[0].Key : Various;
                foreach (var a in by) foreach (var s in a)
                { s.WantAlbum = s.Album; s.WantArtist = one ? s.AlbumArtist : separate ? a.Key : pick; }
            }
            foreach (var g in r.Songs.Where(s => s.NeedsFix).GroupBy(s => Tuple.Create(s.WantAlbum, s.WantArtist)).OrderBy(x => x.Key.Item1))
            {
                var c = new Change { Album = g.Key.Item1, AlbumArtist = g.Key.Item2, Songs = g.ToList() };
                int al = g.Count(s => s.Album != s.WantAlbum);
                c.Why = al > 0 ? "Mix folder: make it one album" : g.All(s => s.AlbumArtist == "") ? "Album artist is missing" : "Album artist does not match";
                r.Changes.Add(c);
            }
            r.Albums = r.Songs.Select(s => Tuple.Create(s.WantAlbum, s.WantArtist)).Distinct().Count();
            return r;
        }

        static bool Same(IEnumerable<Song> g)
        { var f = g.First().AlbumArtist; return f.Trim() != "" && g.All(s => s.AlbumArtist == f); }

        static bool IsMix(string folder, List<Song> s, Settings set)
        {
            if (set.Mix.Contains(folder)) return true;
            if (set.NotMix.Contains(folder)) return false;
            // A playlist folder: five or more songs, mostly from different albums.
            return s.Count >= 5 && s.Select(x => x.Album).Distinct().Count() > s.Count / 2.0;
        }

        static string Sha(byte[] b) { using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(b)).Replace("-", ""); }

        static void SafeReplace(string path, byte[] data)
        {
            string tmp = path + Temp;
            try
            {
                using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write)) { f.Write(data, 0, data.Length); f.Flush(true); }
                if (Sha(File.ReadAllBytes(tmp)) != Sha(data)) throw new IOException("did not save correctly, so it was left alone");
                File.Replace(tmp, path, null);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }

        static bool SameBytes(byte[] a, int ai, byte[] b, int bi)
        { if (a.Length - ai != b.Length - bi) return false; for (int i = 0; i < a.Length - ai; i++) if (a[ai + i] != b[bi + i]) return false; return true; }

        public static FixResult Fix(ScanResult scan, string undoRoot, Action<int, int> progress)
        {
            var res = new FixResult(); var todo = scan.Songs.Where(s => s.NeedsFix).ToList();
            if (todo.Count == 0) return res;
            string run = Path.Combine(undoRoot, DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss-fff")); Directory.CreateDirectory(run);
            using (var log = new StreamWriter(Path.Combine(run, "songs.txt"), false, new UTF8Encoding(false)))
                for (int i = 0; i < todo.Count; i++)
                {
                    var s = todo[i];
                    try
                    {
                        var old = File.ReadAllBytes(s.Path); var t = Tag.Parse(old);
                        if (t.Get("TALB") != s.Album || t.Get("TPE2") != s.AlbumArtist) throw new IOException("changed since it was checked");
                        if (s.WantAlbum != s.Album) t.Set("TALB", s.WantAlbum);
                        t.Set("TPE2", s.WantArtist);
                        var head = t.ToBytes(); var now = new byte[head.Length + old.Length - t.Length];
                        Buffer.BlockCopy(head, 0, now, 0, head.Length);
                        Buffer.BlockCopy(old, t.Length, now, head.Length, old.Length - t.Length);
                        var chk = Tag.Parse(now);
                        if (chk.Get("TALB") != s.WantAlbum || chk.Get("TPE2") != s.WantArtist || !SameBytes(old, t.Length, now, chk.Length))
                            throw new IOException("failed its safety check, so it was left alone");
                        string save = i.ToString("D5") + ".tag";
                        File.WriteAllBytes(Path.Combine(run, save), old.Take(t.Length).ToArray());
                        log.WriteLine(save + "\t" + Sha(now) + "\t" + Sha(old) + "\t" + s.Path); log.Flush();
                        SafeReplace(s.Path, now); res.Done++;
                    }
                    catch (Exception e)
                    {
                        if (!(e is IOException || e is InvalidDataException || e is UnauthorizedAccessException)) throw;
                        res.Problems.Add(s.Rel + ": " + e.Message);
                    }
                    if (progress != null) progress(i + 1, todo.Count);
                }
            if (res.Done == 0) Directory.Delete(run, true);
            foreach (var d in Runs(undoRoot).Skip(20)) Directory.Delete(d, true);
            return res;
        }

        public static List<string> Runs(string undoRoot)
        {
            if (!Directory.Exists(undoRoot)) return new List<string>();
            return Directory.GetDirectories(undoRoot).Where(d => File.Exists(Path.Combine(d, "songs.txt"))).OrderByDescending(d => d, StringComparer.Ordinal).ToList();
        }

        public static FixResult UndoLast(string undoRoot, Action<int, int> progress)
        {
            var res = new FixResult(); var run = Runs(undoRoot).FirstOrDefault(); if (run == null) return res;
            var lines = File.ReadAllLines(Path.Combine(run, "songs.txt"), Encoding.UTF8);
            for (int i = 0; i < lines.Length; i++)
            {
                var c = lines[i].Split(new[] { '\t' }, 4); if (c.Length < 4) continue;
                try
                {
                    var now = File.ReadAllBytes(c[3]); string h = Sha(now);
                    if (h != c[2])
                    {
                        if (h != c[1]) throw new IOException("has changed since the fix, so it was left alone");
                        var tag = File.ReadAllBytes(Path.Combine(run, c[0])); int len = Tag.Parse(now).Length;
                        var old = tag.Concat(now.Skip(len)).ToArray();
                        if (Sha(old) != c[2]) throw new IOException("failed its safety check, so it was left alone");
                        SafeReplace(c[3], old);
                    }
                    res.Done++;
                }
                catch (Exception e)
                {
                    if (!(e is IOException || e is InvalidDataException || e is UnauthorizedAccessException)) throw;
                    res.Problems.Add(Path.GetFileName(c[3]) + ": " + e.Message);
                }
                if (progress != null) progress(i + 1, lines.Length);
            }
            // Keep the saved tags if anything could not be undone.
            if (res.Problems.Count == 0) Directory.Delete(run, true);
            else Directory.Move(run, Path.Combine(undoRoot, "kept " + Path.GetFileName(run)));
            return res;
        }
    }
}
