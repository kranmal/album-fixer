using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using AlbumFixer;

static class Tests
{
    static int failures;
    static void Ok(string name, bool pass) { Console.WriteLine((pass ? "ok    " : "FAIL  ") + name); if (!pass) failures++; }

    static byte[] Mp3(byte version, string album, string artist, string albumArtist)
    {
        var t = new Tag { Head = new byte[] { 73, 68, 51, version, 0, 0 } };
        t.Set("TIT2", "Title"); if (artist != null) t.Set("TPE1", artist); if (album != null) t.Set("TALB", album); if (albumArtist != null) t.Set("TPE2", albumArtist);
        return t.ToBytes().Concat(Enumerable.Range(0, 900).Select(i => (byte)(i * 7))).ToArray();
    }
    static void Put(string path, byte[] data) { Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllBytes(path, data); File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(-1)); }
    static bool Is(string path, string album, string albumArtist) { var t = Tag.ReadFrom(path); return t.Get("TALB") == album && t.Get("TPE2") == albumArtist; }

    [STAThread]
    static int Main(string[] args)
    {
        string root = Path.Combine(Path.GetTempPath(), "album-fixer-tests-" + Guid.NewGuid().ToString("N"));
        try { Run(root); if (args.Length > 0 && args[0] != "") Screenshot(root, args[0]); }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        Console.WriteLine(failures + " failures"); return failures == 0 ? 0 : 1;
    }

    static void Run(string root)
    {
        string m = Path.Combine(root, "music"), undo = Path.Combine(root, "Undo"); var set = new Settings { Folder = m };
        Func<string, string> at = x => Path.Combine(m, x);
        for (int i = 0; i < 8; i++) Put(at("Guests\\" + i + ".mp3"), Mp3((byte)(i % 2 + 3), "Guests", i < 6 ? "Main" : "Main,\u00a0Guest " + i, null));
        for (int i = 0; i < 6; i++) Put(at("Party\\" + i + ".mp3"), Mp3(3, "Album " + i, "Artist " + i, null));
        for (int i = 0; i < 4; i++) Put(at("Compilation\\" + i + ".mp3"), Mp3(3, "Compilation", "Artist " + i, null));
        for (int i = 0; i < 10; i++) Put(at("Hits\\" + i + ".mp3"), Mp3(3, "Greatest Hits", i < 5 ? "One" : "Two", null));
        for (int i = 0; i < 3; i++) Put(at("Own\\" + i + ".mp3"), Mp3(3, "Own", "Artist " + i, "My choice"));
        Put(at("Winter\\1.mp3"), Mp3(3, "\u0417\u0438\u043c\u0430", "\u0414\u043e\u043c", null));
        var before = Directory.GetFiles(m, "*.mp3", SearchOption.AllDirectories).ToDictionary(p => p, File.ReadAllBytes);

        var r = Fixer.Scan(m, set, 30); Ok("spots the mix folder", r.Mixes.SequenceEqual(new[] { "Party" })); set.Mix.Add("Party");
        var f = Fixer.Fix(r, undo, null); Ok("fixes without problems", f.Done == 29 && f.Problems.Count == 0);
        Ok("guest artists join the main album", Enumerable.Range(0, 8).All(i => Is(at("Guests\\" + i + ".mp3"), "Guests", "Main")));
        Ok("mix becomes one album", Enumerable.Range(0, 6).All(i => Is(at("Party\\" + i + ".mp3"), "Party", Fixer.Various)));
        Ok("compilation uses Various Artists", Is(at("Compilation\\2.mp3"), "Compilation", Fixer.Various));
        Ok("same title by two artists stays apart", Is(at("Hits\\0.mp3"), "Greatest Hits", "One") && Is(at("Hits\\9.mp3"), "Greatest Hits", "Two"));
        Ok("keeps an album artist already set", Is(at("Own\\1.mp3"), "Own", "My choice"));
        Ok("handles non-Latin names", Is(at("Winter\\1.mp3"), "\u0417\u0438\u043c\u0430", "\u0414\u043e\u043c"));
        Ok("audio, title and artist unchanged", before.All(b =>
        {
            var n = File.ReadAllBytes(b.Key); Tag x = Tag.Parse(n), y = Tag.Parse(b.Value);
            return x.Get("TIT2") == y.Get("TIT2") && x.Get("TPE1") == y.Get("TPE1") && n.Skip(x.Length).SequenceEqual(b.Value.Skip(y.Length));
        }));
        Ok("second check finds nothing", Fixer.Scan(m, set, 0).Changes.Count == 0);

        Put(at("Party\\new.mp3"), Mp3(3, "Another", "Someone", null)); Fixer.Fix(Fixer.Scan(m, set, 30), undo, null);
        Ok("new download joins its mix", Is(at("Party\\new.mp3"), "Party", Fixer.Various));
        Fixer.UndoLast(undo, null); Ok("undo takes back only the last fix", Is(at("Party\\new.mp3"), "Another", "") && Is(at("Guests\\0.mp3"), "Guests", "Main"));
        string changed = at("Guests\\0.mp3"); var edited = File.ReadAllBytes(changed).Concat(new byte[] { 1 }).ToArray(); Put(changed, edited);
        f = Fixer.UndoLast(undo, null);
        Ok("undo restores the originals exactly", before.Where(b => b.Key != changed).All(b => File.ReadAllBytes(b.Key).SequenceEqual(b.Value)));
        Ok("undo leaves a song changed since", f.Problems.Count == 1 && File.ReadAllBytes(changed).SequenceEqual(edited));

        string e = Path.Combine(root, "edge"), ro = Path.Combine(e, "a", "readonly.mp3"), locked = Path.Combine(e, "b", "locked.mp3"), fresh = Path.Combine(e, "c", "fresh.mp3");
        Put(Path.Combine(e, "none.mp3"), new byte[300]); Put(Path.Combine(e, "other.flac"), new byte[9]); Put(Path.Combine(e, "blank.mp3"), Mp3(3, null, "A", null));
        Put(Path.Combine(e, "cut.mp3"), Mp3(3, "Cut", "A", null).Take(200).ToArray());
        var one = Mp3(3, "One", "A", null); Put(ro, one); Put(locked, Mp3(3, "Two", "A", null)); Put(fresh, one); File.SetLastWriteTimeUtc(fresh, DateTime.UtcNow); File.SetAttributes(ro, FileAttributes.ReadOnly);
        r = Fixer.Scan(e, new Settings(), 30); Ok("skips files it cannot edit", r.Skipped.Count == 4); Ok("waits for a song still downloading", r.Waiting == 1);
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.Read)) f = Fixer.Fix(r, undo, null);
        Ok("reports read-only and in-use songs, unchanged", f.Problems.Count == 2 && File.ReadAllBytes(ro).SequenceEqual(one) && Is(locked, "Two", "")); File.SetAttributes(ro, FileAttributes.Normal);
        Ok("leaves no temporary files", Directory.GetFiles(root, "*albumfixer-tmp", SearchOption.AllDirectories).Length == 0);
    }

    static void Screenshot(string root, string png)
    {
        const string shown = @"C:\Users\Public\Music\Album Fixer demo"; if (Directory.Exists(shown)) throw new IOException(shown + " already exists");
        try
        {
            var demo = new[] { "Paper Lanterns|Wren Hollow|11", "Slow Harbour|The Tin Kites|9", "Midnight Allotment|Okapi Radio|12", "Static Garden|Fable & Moss|8", "Northbound|Ada Quill|10" };
            foreach (var d in demo) { var c = d.Split('|'); for (int i = 0; i < int.Parse(c[2]); i++) Put(Path.Combine(shown, c[0], i + ".mp3"), Mp3(3, c[0], c[1] + (i == 3 ? ",\u00a0Guest" : ""), null)); }
            for (int i = 0; i < 14; i++) Put(Path.Combine(shown, "Road Trip Mix", i + ".mp3"), Mp3(3, "Single " + i, "Artist " + i, null));
            string data = Path.Combine(root, "shot"); Directory.CreateDirectory(data); File.WriteAllText(Path.Combine(data, "settings.txt"), "folder=" + shown);
            Application.EnableVisualStyles(); var f = new MainForm(data, false, true);
            f.Shown += async delegate { await f.Check(0); await Task.Delay(300); using (var b = new Bitmap(f.ClientSize.Width, f.ClientSize.Height)) using (var w = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(w, new Rectangle(0, 0, f.Width, f.Height)); var o = f.PointToScreen(Point.Empty); using (var g = Graphics.FromImage(b)) g.DrawImage(w, f.Left - o.X, f.Top - o.Y); b.Save(png); } f.Close(); };
            Application.Run(f);
        }
        finally { if (Directory.Exists(shown)) Directory.Delete(shown, true); }
    }
}