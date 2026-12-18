using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

// VPXVRC Media Grabber 1.3.4 - Spacegoogie / VPXVRC
// Scan VPX 10.9 table folders, show missing frontend media, preview art
// from VPinMediaDB, download only what is checked. Overwrite is off by default.
class Program {
    [STAThread] static void Main() { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; Application.EnableVisualStyles(); Application.Run(new MainForm()); }
}

class Slot {
    public string Name; public string[] DbPath; public string Ext; public bool Downloadable;
    public Slot(string n, string[] p, string e, bool d) { Name=n; DbPath=p; Ext=e; Downloadable=d; }
}

class TableInfo {
    public string Folder; public string Name; public string VpsId; public string MatchNote;
    public Dictionary<string,object> VpsGame;
    public HashSet<string> Present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public List<string> Missing = new List<string>();
    public bool PlayfieldSquare;
    public string GameHelpPlayfieldFile;
    public string CardFile; public string CardNote;
}

// One database game with everything matching needs precomputed once,
// so a scan never re-normalizes 2,700 names per table.
class VpsEntry {
    public Dictionary<string,object> Game;
    public string Name, NormName, Squashed, JoinedTokens, ManuNorm, ManuTokens, Year;
    public HashSet<string> TokenSet;
    public int TokenCount;
}
class DbSnapshot {
    public List<Dictionary<string,object>> Vps;
    public Dictionary<string,object> Media;
    public List<VpsEntry> Entries = new List<VpsEntry>();
    public Dictionary<string,List<VpsEntry>> ByNorm = new Dictionary<string,List<VpsEntry>>();
    public Dictionary<string,List<VpsEntry>> BySquashed = new Dictionary<string,List<VpsEntry>>();
    public Dictionary<string,List<VpsEntry>> ByToken = new Dictionary<string,List<VpsEntry>>();
    public Dictionary<string,List<VpsEntry>> ByJoined = new Dictionary<string,List<VpsEntry>>();
    public Dictionary<string,Dictionary<string,object>> ById = new Dictionary<string,Dictionary<string,object>>();
}
class ListItem {
    public TableInfo Table; public string Text;
    public ListItem(TableInfo t, string text){Table=t;Text=text;}
    public override string ToString(){return Text;}
}
class MainForm : Form {
    [DllImport("winmm.dll")] static extern int mciSendString(string cmd, System.Text.StringBuilder ret, int len, IntPtr cb);
    static readonly Slot[] Slots = {
        new Slot("Wheel", new[]{"wheel"}, ".png", true),
        new Slot("Playfield", new[]{"1k","table"}, ".png", true),
        new Slot("Backglass", new[]{"1k","bg"}, ".png", true),
        new Slot("ScoreView", new[]{"1k","dmd"}, ".png", true),
        new Slot("GameInfo", new[]{"flyer"}, ".png", true),
        new Slot("Audio", new[]{"audio"}, ".mp3", true),

    };
    const string VpsUrl = "https://virtualpinballspreadsheet.github.io/vps-db/db/vpsdb.json";
    const string MediaUrl = "https://raw.githubusercontent.com/superhac/vpinmediadb/main/vpinmdb.json";

    TextBox folderBox; CheckedListBox slotList; TreeView tableList;
    ListBox detailList; PictureBox preview; Label status; TextBox manualBox; ListBox manualList; string playingUrl; DateTime lastPreviewClick; CheckBox overwriteBox; CheckBox backupBox; Button scanBtn, downloadBtn, refreshBtn;
    bool refreshingLists; DateTime listsLoadedUtc; string listsNote = "";
    List<TableInfo> tables = new List<TableInfo>();
    volatile DbSnapshot db;
    bool scanning;
    Dictionary<string,List<string>> cardIndex = new Dictionary<string,List<string>>();

    public MainForm() {
        Text = "VPXVRC Media Grabber 1.3.4";
        Width = 1180; Height = 860;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Color.FromArgb(24, 18, 43);
        Font = new Font("Segoe UI", 10f);
        folderBox = new TextBox { Left=10, Top=10, Width=620, Text=@"C:\VPX\Tables" };
        try { var sf = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.txt");
              if (File.Exists(sf)) { var saved = File.ReadAllText(sf).Trim();
                  if (saved.Length>0) folderBox.Text = saved; } } catch {}
        var browse = new Button { Left=640, Top=8, Width=90, Text="Browse..." };
        browse.Click += (s,e)=>{ using(var d=new FolderBrowserDialog()){ if(d.ShowDialog()==DialogResult.OK) folderBox.Text=d.SelectedPath; } };
        scanBtn = new Button { Left=740, Top=8, Width=90, Text="Scan" };
        scanBtn.Click += (s,e)=>{ try { File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.txt"), folderBox.Text); } catch {} Scan(); };
        refreshBtn = new Button { Left=840, Top=8, Width=110, Text="Refresh lists" };
        refreshBtn.Click += (s,e)=>StartBackgroundRefresh(true);
        downloadBtn = new Button { Left=960, Top=8, Width=190, Text="Download checked" };
        downloadBtn.Click += (s,e)=>DownloadChecked();
        var slotLabel = new Label { Left=10, Top=42, Width=200, Text="Media to check:" };
        slotList = new CheckedListBox { Left=10, Top=64, Width=200, Height=628, CheckOnClick=true };
        foreach (var sl in Slots) slotList.Items.Add(sl.Name, sl.Name=="Wheel");
        slotList.ItemCheck += (s,e)=>BeginInvoke(new Action(()=>{ RefreshList(); ShowDetails(); }));
        var tableLabel = new Label { Left=528, Top=42, Width=152, Text="Tables:" };
        tableList = new TreeView { Left=220, Top=96, Width=460, Height=668, CheckBoxes=true, HideSelection=false };
        tableList.AfterSelect += (s,e)=>{ mciSendString("close sample", null, 0, IntPtr.Zero); ShowDetails(); };
        tableList.AfterCheck += (s,e)=>{
            // Checking a group checks its tables; checking a table checks its media.
            foreach (TreeNode child in e.Node.Nodes) {
                child.Checked = e.Node.Checked;
                foreach (TreeNode leaf in child.Nodes) leaf.Checked = e.Node.Checked;
            }
        };
        var searchBox = new TextBox { Left=220, Top=64, Width=300 };
        var searchLabel = new Label { Left=220, Top=42, Width=200, Text="Find table:" };
        searchBox.TextChanged += (s,e)=>{
            string q = searchBox.Text.ToLowerInvariant();
            if (q.Length==0) return;
            foreach (TreeNode group in tableList.Nodes)
                foreach (TreeNode tn in group.Nodes)
                    if (tn.Text.ToLowerInvariant().Contains(q)) {
                        group.Expand(); tableList.SelectedNode = tn; tn.EnsureVisible(); return;
                    }
        };
        var selectAllBtn = new Button { Left=528, Top=62, Width=152, Text="Select all available" };
        selectAllBtn.Click += (s,e)=>{
            int n=0;
            foreach (TreeNode group in tableList.Nodes)
                foreach (TreeNode tn in group.Nodes) {
                    var li = tn.Tag as ListItem; if (li==null || li.Table==null) continue;
                    foreach (TreeNode leaf in tn.Nodes) {
                        var sl = FindSlot(leaf.Tag as string); string md5;
                        bool avail = sl!=null && (li.Table.Missing.Contains(leaf.Tag as string) || overwriteBox.Checked) && (MediaField(li.Table, sl, out md5)!=null || (sl.Name=="InstructionCard" && li.Table.VpsGame!=null));
                        leaf.Checked = avail; if (avail) n++;
                    }
                    bool any=false; foreach (TreeNode leaf in tn.Nodes) if (leaf.Checked) any=true;
                    tn.Checked = any;
                }
            status.Text = n + " available items checked. Press Download checked when ready.";
        };
        var detailLabel = new Label { Left=690, Top=42, Width=460, Text="Missing media (click to preview):" };
        detailList = new ListBox { Left=690, Top=64, Width=460, Height=120 };
        detailList.SelectedIndexChanged += (s,e)=>PreviewSelected();
        detailList.MouseClick += (s,e)=>PreviewSelected();
        preview = new PictureBox { Left=690, Top=194, Width=460, Height=340, SizeMode=PictureBoxSizeMode.Zoom, BorderStyle=BorderStyle.FixedSingle, BackColor=Color.White };
        overwriteBox = new CheckBox { Left=20, Top=712, Width=200, Height=28, Text="Overwrite existing media", Padding=new Padding(4,0,0,0) };
        backupBox = new CheckBox { Left=20, Top=740, Width=200, Height=28, Text="Back up before overwrite", Checked=true, Padding=new Padding(4,0,0,0) };
        var manualLabel = new Label { Left=690, Top=544, Width=460, Text="Manual match (type a table name, click a result):" };
        manualBox = new TextBox { Left=690, Top=566, Width=360 };
        var manualBtn = new Button { Left=1058, Top=564, Width=92, Text="Search" };
        manualList = new ListBox { Left=690, Top=594, Width=460, Height=158 };
        manualBtn.Click += (s,e)=>ManualSearch();
        manualBox.KeyDown += (s,e)=>{ if (e.KeyCode==Keys.Enter) ManualSearch(); };
        manualList.DoubleClick += (s,e)=>ManualPick();
        manualList.SelectedIndexChanged += (s,e)=>ManualPreview();
        status = new Label { Left=10, Top=770, Width=1140, Height=52, Text="Pick your Tables folder and press Scan. Nothing is downloaded or changed until you check tables and press Download checked. Existing media is only replaced if you turn on Overwrite." };
        Controls.AddRange(new Control[]{folderBox,browse,scanBtn,refreshBtn,downloadBtn,slotLabel,slotList,tableLabel,tableList,detailLabel,detailList,preview,status,overwriteBox,backupBox,searchBox,searchLabel,selectAllBtn,manualLabel,manualBox,manualBtn,manualList});
        var panel = Color.FromArgb(38, 30, 64);
        var ink = Color.FromArgb(240, 238, 255);
        var accent = Color.FromArgb(124, 92, 255);
        foreach (Control c in Controls) { c.ForeColor = ink; }
        folderBox.BackColor = panel; folderBox.BorderStyle = BorderStyle.FixedSingle;
        slotList.BackColor = panel; detailList.BackColor = panel;
        tableList.BackColor = panel; tableList.ForeColor = ink; tableList.LineColor = accent;
        preview.BackColor = panel; manualBox.BackColor = panel; searchBox.BackColor = panel; manualList.BackColor = panel;
        foreach (var b in new[]{browse, scanBtn, refreshBtn, downloadBtn, manualBtn, selectAllBtn}) {
            b.BackColor = accent; b.ForeColor = Color.White;
            b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderSize = 0;
            b.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
        }
        downloadBtn.BackColor = Color.FromArgb(0, 168, 150);
        slotLabel.Font = tableLabel.Font = detailLabel.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
        status.ForeColor = Color.FromArgb(190, 220, 255);
    }

    List<string> SelectedSlots() {
        var r = new List<string>();
        foreach (var i in slotList.CheckedItems) r.Add(i.ToString());
        return r;
    }
    Slot FindSlot(string name) { foreach (var s in Slots) if (s.Name==name) return s; return null; }

    // Proper slots, no tricks: wheel art is (Wheel), playfield is
    // (Playfield), flyer is (GameInfo), card is (InstructionCard).
    // A square (Playfield) file is wheel art in the wrong slot; the
    // rename button moves it to (Wheel) so playfields can land right.
    bool EffectiveHave(TableInfo t, string slotName) {
        if (slotName=="Playfield" && t.PlayfieldSquare)
            return false;
        if (slotName=="InstructionCard")
            return t.Present.Contains("InstructionCard");
        return t.Present.Contains(slotName);
    }
    string LeafLabel(TableInfo t, string slotName) {
        bool have = EffectiveHave(t, slotName);
        if (slotName=="Playfield" && t.PlayfieldSquare)
            return "Playfield";
        if (slotName=="InstructionCard")
            return have ? "InstructionCard (already have)" : "InstructionCard";
        return have ? slotName + " (already have)" : slotName;
    }
    TreeNode MakeTableNode(TableInfo t, List<string> sel, HashSet<string> wasChecked) {
        var tn = new TreeNode(t.Name) { Tag = new ListItem(t, t.Name) };
        foreach (var slotName in sel)
            tn.Nodes.Add(new TreeNode(LeafLabel(t, slotName)) { Tag = slotName });
        if (wasChecked.Contains(t.Folder)) { tn.Checked=true; foreach (TreeNode leaf in tn.Nodes) leaf.Checked=true; }
        return tn;
    }

    static readonly Regex RxParen = new Regex(@"\([^)]*\)", RegexOptions.Compiled);
    static readonly Regex RxBracket = new Regex(@"\[[^\]]*\]", RegexOptions.Compiled);
    static readonly Regex RxJunk = new Regex(@"\b(vpw|remastered|vr room|vrroom|vr|mr|dt|fs|le|pro|premium|limited edition|original|mod|mega|360|conversion|hybrid room|best dmd|bg not working|with vr|ext2k|jp|g5k|nfozzy|fleep|teisen|tombg|lw|bw|automaticos)\b", RegexOptions.Compiled);
    static readonly Regex RxVer1 = new Regex(@"\bv?\d+(\.\d+)+\b", RegexOptions.Compiled);
    static readonly Regex RxVer2 = new Regex(@"\bv\d+\b", RegexOptions.Compiled);
    static readonly Regex RxVer3 = new Regex(@"\bver\d+(\.\d+)*\b", RegexOptions.Compiled);
    static readonly Regex RxNonAlnum = new Regex(@"[^a-z0-9]+", RegexOptions.Compiled);
    static readonly Regex RxSpaces = new Regex(@"\s+", RegexOptions.Compiled);
    static readonly Regex RxArticle = new Regex(@"^(.*) (the|a|an)$", RegexOptions.Compiled);
    static readonly Regex RxManuYear = new Regex(@"\(([^()]*?)\s*(\d{4})\)", RegexOptions.Compiled);
    static readonly Regex RxSlot = new Regex(@"^\(([^)]+)\)\s*(.*)$", RegexOptions.Compiled);
    static readonly Regex RxYearTok = new Regex(@"\b(19|20)\d{2}\b", RegexOptions.Compiled);

    static string Norm(string s) {
        if (s==null) return "";
        s = s.ToLowerInvariant().Replace("_", " ").Replace("-", " ");
        s = RxParen.Replace(s, " ");
        s = RxBracket.Replace(s, " ");
        s = RxJunk.Replace(s, " ");
        s = RxVer1.Replace(s, " ");
        s = RxVer2.Replace(s, " ");
        s = RxVer3.Replace(s, " ");
        s = RxNonAlnum.Replace(s, " ");
        s = RxSpaces.Replace(s, " ").Trim();
        var art = RxArticle.Match(s);
        if (art.Success) s = art.Groups[2].Value + " " + art.Groups[1].Value;
        return s;
    }

    // Lists are cached beside the exe (vpsdb.json / vpinmdb.json).
    // Scan uses the cache instantly; a cache older than 24 hours is
    // refreshed in the background, never blocking the scan. The
    // Refresh lists button forces that same background refresh.
    string CachePath(string name) {
        return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, name);
    }
    static void AddTo(Dictionary<string,List<VpsEntry>> map, string key, VpsEntry e) {
        if (key==null || key.Length==0) return;
        List<VpsEntry> list;
        if (!map.TryGetValue(key, out list)) { list = new List<VpsEntry>(); map[key]=list; }
        list.Add(e);
    }
    // Parse both lists and build the match index once. Every scan after
    // this is dictionary lookups instead of rescanning the whole
    // database (with regexes) three times per table.
    bool TryParseDbs(string vpsJson, string mediaJson, out DbSnapshot snap) {
        snap = null;
        try {
            var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var arr = ser.DeserializeObject(vpsJson) as object[];
            if (arr==null || arr.Length==0) return false;
            var media = ser.DeserializeObject(mediaJson) as Dictionary<string,object>;
            if (media==null || media.Count==0) return false;
            snap = new DbSnapshot { Media = media, Vps = new List<Dictionary<string,object>>() };
            foreach (var o in arr) {
                var g = o as Dictionary<string,object>;
                if (g==null) { snap=null; return false; }
                snap.Vps.Add(g);
                string gn = g.ContainsKey("name") ? Convert.ToString(g["name"]) : "";
                var toks = Tokens(gn);
                var e = new VpsEntry {
                    Game = g, Name = gn,
                    NormName = Norm(gn),
                    TokenSet = new HashSet<string>(toks),
                    TokenCount = toks.Count,
                    JoinedTokens = string.Join("", toks.ToArray()),
                    ManuNorm = g.ContainsKey("manufacturer") ? Norm(Convert.ToString(g["manufacturer"])) : null,
                    ManuTokens = g.ContainsKey("manufacturer") ? string.Join(" ", Tokens(Convert.ToString(g["manufacturer"])).ToArray()) : null,
                    Year = g.ContainsKey("year") ? Convert.ToString(g["year"]) : null
                };
                e.Squashed = e.NormName.Replace(" ", "");
                snap.Entries.Add(e);
                AddTo(snap.ByNorm, e.NormName, e);
                AddTo(snap.BySquashed, e.Squashed, e);
                AddTo(snap.ByJoined, e.JoinedTokens, e);
                foreach (var tok in e.TokenSet) AddTo(snap.ByToken, tok, e);
                if (g.ContainsKey("id")) snap.ById[Convert.ToString(g["id"])] = g;
            }
            return true;
        } catch { snap = null; return false; }
    }
    bool TryLoadCache(out DateTime cacheUtc) {
        cacheUtc = DateTime.MinValue;
        string vp = CachePath("vpsdb.json"), mp = CachePath("vpinmdb.json");
        if (!File.Exists(vp) || !File.Exists(mp)) return false;
        DbSnapshot snap;
        try {
            if (!TryParseDbs(File.ReadAllText(vp), File.ReadAllText(mp), out snap))
                return false;
        } catch { return false; }
        db = snap;
        var a = File.GetLastWriteTimeUtc(vp); var b = File.GetLastWriteTimeUtc(mp);
        cacheUtc = a < b ? a : b;
        listsLoadedUtc = cacheUtc;
        return true;
    }
    // Download fresh lists, validate them, then replace the cache.
    // Throws on failure and leaves any existing cache untouched.
    void DownloadAndCache() {
        string vpsJson, mediaJson;
        using (var wc = new WebClient()) {
            vpsJson = wc.DownloadString(VpsUrl);
            mediaJson = wc.DownloadString(MediaUrl);
        }
        DbSnapshot snap;
        if (!TryParseDbs(vpsJson, mediaJson, out snap))
            throw new Exception("Downloaded lists were not valid, keeping saved lists.");
        string vp = CachePath("vpsdb.json"), mp = CachePath("vpinmdb.json");
        string vt = vp + "." + Guid.NewGuid().ToString("N") + ".tmp";
        string mt = mp + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(vt, vpsJson);
        File.WriteAllText(mt, mediaJson);
        if (File.Exists(vp)) File.Replace(vt, vp, null); else File.Move(vt, vp);
        if (File.Exists(mp)) File.Replace(mt, mp, null); else File.Move(mt, mp);
        // Swap references whole; a scan already matching keeps the old
        // lists, the next scan (or the refresh completion) uses these.
        db = snap;
        listsLoadedUtc = DateTime.UtcNow;
    }
    void UiStatus(string text) {
        try {
            if (InvokeRequired) BeginInvoke(new Action(()=>{ status.Text = text; }));
            else status.Text = text;
        } catch {}
    }
    void StartBackgroundRefresh(bool manual) {
        if (refreshingLists) {
            if (manual) UiStatus("Already refreshing the table and media lists in the background...");
            return;
        }
        refreshingLists = true;
        try {
            if (InvokeRequired) BeginInvoke(new Action(()=>{ if (refreshBtn!=null) refreshBtn.Enabled = false; }));
            else if (refreshBtn!=null) refreshBtn.Enabled = false;
        } catch {}
        UiStatus("Refreshing table and media lists in the background. You can keep scanning and downloading.");
        var th = new Thread(()=>{
            string err = null;
            try { DownloadAndCache(); } catch (Exception ex) { err = ex.Message; }
            try {
                BeginInvoke(new Action(()=>{
                    refreshingLists = false;
                    if (refreshBtn!=null) refreshBtn.Enabled = true;
                    if (err!=null) {
                        status.Text = "List refresh failed (" + err + "). Still using the saved lists.";
                        return;
                    }
                    listsNote = "";
                    var snap = db; var current = tables;
                    if (!scanning && current.Count>0) {
                        status.Text = "Lists refreshed, re-matching tables...";
                        var th2 = new Thread(()=>{
                            Parallel.ForEach(current, t=>Match(t, snap));
                            try { BeginInvoke(new Action(()=>{
                                if (!scanning) RefreshList();
                                status.Text += " Table and media lists refreshed.";
                            })); } catch {}
                        });
                        th2.IsBackground = true; th2.Start();
                        return;
                    }
                    status.Text += " Table and media lists refreshed.";
                }));
            } catch {}
        });
        th.IsBackground = true;
        th.Start();
    }
    void EnsureDbs() {
        if (db!=null) {
            if ((DateTime.UtcNow - listsLoadedUtc).TotalHours >= 24)
                StartBackgroundRefresh(false);
            return;
        }
        DateTime cacheUtc;
        if (TryLoadCache(out cacheUtc)) {
            double ageHours = (DateTime.UtcNow - cacheUtc).TotalHours;
            if (ageHours < 24) {
                listsNote = " Using saved table/media lists (under a day old), no download needed.";
            } else {
                listsNote = " Using saved table/media lists, refreshing them in the background.";
                StartBackgroundRefresh(false);
            }
            return;
        }
        // First run (or unreadable cache): one download, then cached.
        UiStatus("Downloading table and media lists, first time only... this may take a while, please be patient.");
        DownloadAndCache();
        listsNote = " Lists saved beside the program, next scan will be instant.";
    }

    static readonly HashSet<string> TokenStop = new HashSet<string>(
        "vpw remastered vrroom vr mr dt fs le pro premium limited edition original mod mega conversion hybrid ext2k jp g5k nfozzy fleep teisen tombg lw bw automaticos the a an studio minimal vrr rc".Split(' '));
    static bool IsVersionToken(string tok) {
        // ^v?\d+(\.\d+)*$ without a regex per token.
        int i = (tok.Length>0 && tok[0]=='v') ? 1 : 0;
        if (i>=tok.Length) return false;
        bool digit=false;
        for (; i<tok.Length; i++) {
            char c = tok[i];
            if (c>='0' && c<='9') digit=true;
            else if (c=='.' && digit) digit=false;
            else return false;
        }
        return digit;
    }
    static List<string> Tokens(string s) {
        s = (s ?? "").ToLowerInvariant().Replace("_"," ").Replace("-"," ").Replace("/"," ");
        s = RxYearTok.Replace(s, " ");
        s = RxNonAlnum.Replace(s, " ");
        var list = new List<string>();
        var seen = new HashSet<string>();
        foreach (var tok in s.Split(new[]{' '}, StringSplitOptions.RemoveEmptyEntries)) {
            if (TokenStop.Contains(tok)) continue;
            if (tok.Length>2 && IsVersionToken(tok)) continue;
            if (seen.Add(tok)) list.Add(tok);
        }
        return list;
    }

    void Match(TableInfo t) { Match(t, db); }
    void Match(TableInfo t, DbSnapshot snap) {
        t.VpsId = null; t.VpsGame = null;
        if (snap==null) { t.MatchNote = "offline - scan only"; return; }
        // Folder like "Bad Cats (Williams 1989) Remastered": title comes
        // before the manufacturer/year block, author junk after it.
        string name = t.Name; string manu=null; string year=null;
        var m = RxManuYear.Match(name);
        if (m.Success) {
            manu = Regex.Replace(m.Groups[1].Value, @"([a-zA-Z])(\d)", "$1 $2");
            year = m.Groups[2].Value;
            name = name.Substring(0, m.Index);
            if (Norm(name).Length==0) name = t.Name.Replace(m.Value, " ");
        }
        string want = Norm(name);
        string wantSquashed = want.Replace(" ", "");
        string manuNorm = manu==null ? null : Norm(manu);
        // Exact match by dictionary, spacing-insensitive included
        // (AbraCaDabra vs Abra Ca Dabra).
        var hitSet = new HashSet<VpsEntry>();
        var hits = new List<VpsEntry>();
        List<VpsEntry> bucket;
        if (snap.ByNorm.TryGetValue(want, out bucket))
            foreach (var e in bucket) if (hitSet.Add(e)) hits.Add(e);
        if (snap.BySquashed.TryGetValue(wantSquashed, out bucket))
            foreach (var e in bucket) if (hitSet.Add(e)) hits.Add(e);
        if (hits.Count>1 && (manu!=null || year!=null)) {
            var scored = new List<VpsEntry>();
            int best = -1;
            foreach (var e in hits) {
                int score = 0;
                if (manuNorm!=null && e.ManuNorm == manuNorm) score++;
                if (year!=null && e.Year == year) score++;
                if (score>best) { best=score; scored.Clear(); scored.Add(e); }
                else if (score==best) scored.Add(e);
            }
            if (best>0) hits = scored;
        }
        if (hits.Count==1) { t.VpsId = Convert.ToString(hits[0].Game["id"]); t.VpsGame=hits[0].Game; t.MatchNote="matched"; return; }
        // Scoring fallback: folder names carry edition and author junk
        // (AC-DC LUCI Premium VR) while the database carries it in
        // parentheses (AC/DC (LUCI Premium)). Only games sharing a word
        // (or the exact joined words) can score, so only those are
        // looked at. Unique clear winner only.
        var wantTokens = Tokens(name);
        string wantJoined = string.Join("", wantTokens.ToArray());
        string manuTokens = manu==null ? null : string.Join(" ", Tokens(manu).ToArray());
        var candidates = new HashSet<VpsEntry>();
        foreach (var tok in wantTokens)
            if (snap.ByToken.TryGetValue(tok, out bucket))
                foreach (var e in bucket) candidates.Add(e);
        if (snap.ByJoined.TryGetValue(wantJoined, out bucket))
            foreach (var e in bucket) candidates.Add(e);
        VpsEntry bestGame = null; int bestScore = -999; int secondScore = -999;
        foreach (var e in candidates) {
            if (e.TokenCount==0 || wantTokens.Count==0) continue;
            int inter = 0;
            foreach (var tok in wantTokens) if (e.TokenSet.Contains(tok)) inter++;
            if (inter==0 && wantJoined!=e.JoinedTokens) continue;
            int score = inter*2 - Math.Abs(wantTokens.Count - e.TokenCount);
            if (wantJoined==e.JoinedTokens) score += 4;
            if (manuTokens!=null && e.ManuTokens == manuTokens) score += 2;
            if (year!=null && e.Year==year) score += 2;
            if (score>bestScore) { secondScore=bestScore; bestScore=score; bestGame=e; }
            else if (score>secondScore) secondScore=score;
        }
        if (bestGame!=null && bestScore>secondScore && bestScore>=2) {
            t.VpsId = Convert.ToString(bestGame.Game["id"]); t.VpsGame=bestGame.Game; t.MatchNote="matched";
            return;
        }
        // Containment fallback, same trick manual search uses: if the
        // database title sits inside the folder name (or the other way
        // round) and one winner stands out by manufacturer/year, take
        // it. Names are precomputed, so this pass is plain string
        // checks. No guessing on ties.
        string fullNorm = Norm(t.Name);
        VpsEntry cBest=null; int cScore=-999, cSecond=-999;
        foreach (var e in snap.Entries) {
            if (e.NormName.Length<4) continue;
            if (!fullNorm.Contains(e.NormName) && !e.NormName.Contains(want)) continue;
            int score = e.NormName.Length;
            if (manuNorm!=null && e.ManuNorm==manuNorm) score += 50;
            if (year!=null && e.Year==year) score += 50;
            if (score>cScore) { cSecond=cScore; cScore=score; cBest=e; }
            else if (score>cSecond) cSecond=score;
        }
        if (cBest!=null && cScore>cSecond) {
            t.VpsId = Convert.ToString(cBest.Game["id"]); t.VpsGame=cBest.Game; t.MatchNote="matched";
        }
        else if (bestGame!=null && bestScore==secondScore) { t.MatchNote="ambiguous match - not downloaded"; }
        else { t.MatchNote="no VPS match"; }
    }

    void IndexCards() {
        cardIndex.Clear();
        string root = "";
        if (root.Length==0 || !Directory.Exists(root)) return;
        foreach (var f in Directory.GetFiles(root, "*.*", SearchOption.AllDirectories)) {
            string ext = Path.GetExtension(f).ToLowerInvariant();
            if (ext!=".png" && ext!=".jpg" && ext!=".jpeg" && ext!=".webp" && ext!=".gif") continue;
            string stem = Path.GetFileNameWithoutExtension(f);
            stem = Regex.Replace(stem, @"^\([^)]+\)\s*", "");
            string key = Norm(stem);
            if (key.Length==0) continue;
            List<string> list;
            if (!cardIndex.TryGetValue(key, out list)) { list = new List<string>(); cardIndex[key]=list; }
            if (!list.Contains(f)) list.Add(f);
        }
    }
    void MatchCard(TableInfo t) {
        t.CardFile = null; t.CardNote = null;
        if (cardIndex.Count==0) { t.CardNote = "no instruction cards folder set"; return; }
        var keys = new List<string>();
        string name = t.Name;
        var m = Regex.Match(name, @"\(([^()]*?)\s*(\d{4})\)");
        if (m.Success) keys.Add(Norm(name.Substring(0, m.Index)));
        keys.Add(Norm(name));
        var found = new List<string>();
        foreach (var k in keys) {
            List<string> list;
            if (k.Length>0 && cardIndex.TryGetValue(k, out list))
                foreach (var f in list) if (!found.Contains(f)) found.Add(f);
        }
        if (found.Count==1) t.CardFile = found[0];
        else if (found.Count>1) t.CardNote = "more than one card matches (" + found.Count + "), not copied";
        else t.CardNote = "no card found in cards folder";
    }

    // Image size from the file header only. Image.FromFile decodes the
    // whole picture (and locks the file); doing that for every media
    // file, several times per scan, was half the scan time.
    static bool TryImageSize(string path, out int width, out int height) {
        width = 0; height = 0;
        try {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) {
                var head = new byte[32];
                int got = fs.Read(head, 0, head.Length);
                if (got>=24 && head[0]==0x89 && head[1]==0x50 && head[2]==0x4E && head[3]==0x47) {
                    width = (head[16]<<24)|(head[17]<<16)|(head[18]<<8)|head[19];
                    height = (head[20]<<24)|(head[21]<<16)|(head[22]<<8)|head[23];
                    return width>0 && height>0;
                }
                if (got>=10 && head[0]==0x47 && head[1]==0x49 && head[2]==0x46) {
                    width = head[6]|(head[7]<<8); height = head[8]|(head[9]<<8);
                    return width>0 && height>0;
                }
                if (got>=30 && head[0]==0x52 && head[1]==0x49 && head[2]==0x46 && head[3]==0x46 &&
                    head[8]==0x57 && head[9]==0x45 && head[10]==0x42 && head[11]==0x50) {
                    string kind = Encoding.ASCII.GetString(head, 12, 4);
                    if (kind=="VP8X") {
                        width = 1 + (head[24]|(head[25]<<8)|(head[26]<<16));
                        height = 1 + (head[27]|(head[28]<<8)|(head[29]<<16));
                        return true;
                    }
                    if (kind=="VP8L" && got>=25) {
                        int bits = head[21]|(head[22]<<8)|(head[23]<<16)|(head[24]<<24);
                        width = 1 + (bits & 0x3FFF); height = 1 + ((bits>>14) & 0x3FFF);
                        return true;
                    }
                    if (kind=="VP8 " && got>=30) {
                        width = (head[26]|(head[27]<<8)) & 0x3FFF;
                        height = (head[28]|(head[29]<<8)) & 0x3FFF;
                        return width>0 && height>0;
                    }
                    return false;
                }
                if (got>=2 && head[0]==0xFF && head[1]==0xD8) {
                    // JPEG: walk segments to the start-of-frame marker.
                    fs.Position = 2;
                    while (true) {
                        int marker = fs.ReadByte();
                        if (marker<0) return false;
                        if (marker!=0xFF) continue;
                        int code = fs.ReadByte();
                        while (code==0xFF) code = fs.ReadByte();
                        if (code<0) return false;
                        if (code==0xD8 || code==0x01 || (code>=0xD0 && code<=0xD7)) continue;
                        int hi = fs.ReadByte(), lo = fs.ReadByte();
                        if (hi<0 || lo<0) return false;
                        int len = (hi<<8)|lo;
                        bool sof = (code>=0xC0 && code<=0xCF) && code!=0xC4 && code!=0xC8 && code!=0xCC;
                        if (sof) {
                            var buf = new byte[5];
                            if (fs.Read(buf, 0, 5)<5) return false;
                            height = (buf[1]<<8)|buf[2]; width = (buf[3]<<8)|buf[4];
                            return width>0 && height>0;
                        }
                        if (len<2) return false;
                        fs.Seek(len-2, SeekOrigin.Current);
                    }
                }
            }
        } catch {}
        return false;
    }
    static bool IsImageExt(string ext) {
        return ext==".png"||ext==".jpg"||ext==".jpeg"||ext==".webp"||ext==".gif";
    }
    bool MoveAside(string medias, string f) {
        // Duplicate slot file: preserved in medias\backup, never deleted,
        // so the frontend only ever sees one file per slot.
        try {
            var backupDir = Path.Combine(medias, "backup");
            Directory.CreateDirectory(backupDir);
            string dest = Path.Combine(backupDir, Path.GetFileName(f));
            if (File.Exists(dest))
                dest = Path.Combine(backupDir, Path.GetFileNameWithoutExtension(f) + ".bak-" +
                    DateTime.Now.ToString("yyyyMMdd-HHmmss") + Path.GetExtension(f));
            if (File.Exists(dest)) return false;
            File.Move(f, dest);
            return true;
        } catch { return false; }
    }
    class MediaFile {
        public string Path, Slot, Proper, NewSlot, Rest;
        public bool Gone;
    }
    // Proper slots, fixed automatically on Scan. Nothing deleted,
    // existing files never overwritten. Order matters: square wheel
    // art leaves (Playfield) first, then portrait (GameHelp)
    // playfields can land in (Playfield). If the proper slot is
    // already taken, the duplicate moves to medias\backup instead
    // of sitting in the wrong slot forever.
    // One folder listing, header-only image sizes, slot occupancy in
    // memory. Returns the media files as they stand after any moves,
    // so the caller does not list the folder again.
    List<string> FixLabels(string medias, string tableName, out int fixedCount) {
        fixedCount = 0;
        var result = new List<string>();
        if (!Directory.Exists(medias)) return result;
        string[] files;
        try { files = Directory.GetFiles(medias); } catch { return result; }
        var items = new List<MediaFile>();
        var slotCounts = new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in files) {
            names.Add(Path.GetFileName(f));
            var item = new MediaFile { Path=f };
            var mm = RxSlot.Match(Path.GetFileName(f));
            if (mm.Success) {
                item.Slot = mm.Groups[1].Value.Trim();
                item.Rest = mm.Groups[2].Value.Trim();
                foreach (var known in new[]{"Wheel","Playfield","Backglass","ScoreView","GameInfo","InstructionCard","GameHelp","Audio"})
                    if (string.Equals(item.Slot, known, StringComparison.OrdinalIgnoreCase)) item.Proper = known;
                if (item.Proper!=null) {
                    int c; slotCounts.TryGetValue(item.Proper, out c); slotCounts[item.Proper]=c+1;
                    item.NewSlot = item.Proper;
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (IsImageExt(ext) && (item.Proper=="Playfield" || item.Proper=="GameHelp")) {
                        int w, h;
                        if (TryImageSize(f, out w, out h) && h>0) {
                            double ratio = (double)w/h;
                            if (item.Proper=="Playfield" && ratio>0.9 && ratio<1.1) item.NewSlot = "Wheel";
                            if (item.Proper=="GameHelp" && ratio<0.8) item.NewSlot = "Playfield";
                        }
                    }
                }
            }
            items.Add(item);
        }
        for (int pass = 0; pass < 3; pass++) {
            foreach (var item in items) {
                if (item.Gone || item.Proper==null) continue;
                bool mislabeled = item.NewSlot != item.Proper;
                if (pass==0 && !(item.Proper=="Playfield" && item.NewSlot=="Wheel")) continue;
                if (pass==1 && !(item.Proper=="GameHelp" && item.NewSlot=="Playfield")) continue;
                if (pass==2 && mislabeled) continue;
                string ext = Path.GetExtension(item.Path).ToLowerInvariant();
                string rest = item.Rest.Length==0 ? tableName + ext : item.Rest;
                string destName = "(" + item.NewSlot + ") " + rest;
                string dest = Path.Combine(medias, destName);
                if (string.Equals(dest, item.Path, StringComparison.OrdinalIgnoreCase)) continue;
                int occupants; slotCounts.TryGetValue(item.NewSlot, out occupants);
                bool slotTaken = mislabeled && occupants>0;
                if (slotTaken || names.Contains(destName)) {
                    if (MoveAside(medias, item.Path)) {
                        fixedCount++; item.Gone=true;
                        names.Remove(Path.GetFileName(item.Path));
                        slotCounts[item.Proper]--;
                    }
                    continue;
                }
                try {
                    File.Move(item.Path, dest); fixedCount++;
                    names.Remove(Path.GetFileName(item.Path)); names.Add(destName);
                    slotCounts[item.Proper]--;
                    int c; slotCounts.TryGetValue(item.NewSlot, out c); slotCounts[item.NewSlot]=c+1;
                    item.Path = dest; item.Proper = item.NewSlot; item.Slot = item.NewSlot; item.Rest = rest;
                } catch {}
            }
        }
        foreach (var item in items) if (!item.Gone) result.Add(item.Path);
        return result;
    }

    void Scan() {
        if (scanning) return;
        string root = folderBox.Text;
        if (!Directory.Exists(root)) {
            tableList.Nodes.Clear();
            status.Text = "That folder does not exist: " + root + "  Use Browse and pick your Tables folder, the one that contains a folder for each table.";
            return;
        }
        scanning = true;
        scanBtn.Enabled = false; scanBtn.Text = "Scanning...";
        downloadBtn.Enabled = false;
        status.Text = "Scanning " + root + " ...";
        DbSnapshot snap = null;
        string note = "";
        var worker = new Thread(()=>{
            // Loading and indexing the saved lists happens here too, so
            // the window never sits frozen on "Scanning..." with no count.
            UiStatus("Loading saved table and media lists...");
            try { EnsureDbs(); snap = db; } catch { snap = null; }
            note = listsNote;
            IndexCards();
            int labelsFixed = 0, errors = 0, doneCount = 0;
            var found = new List<TableInfo>();
            string fail = null; int loose = 0;
            try {
                var dirs = Directory.GetDirectories(root);
                Array.Sort(dirs);
                var results = new TableInfo[dirs.Length];
                long lastReport = 0;
                // Tables are independent folders: scan a few at once.
                // Matching is dictionary lookups against the index, so
                // this is folder listing, not database searching.
                Parallel.For(0, dirs.Length,
                    new ParallelOptions { MaxDegreeOfParallelism = 4 },
                    i => {
                        string dir = dirs[i];
                        try {
                            bool hasVpx = false;
                            foreach (var vf in Directory.EnumerateFiles(dir, "*.vpx")) { hasVpx = true; break; }
                            if (hasVpx) {
                            var t = new TableInfo { Folder=dir, Name=Path.GetFileName(dir) };
                            int fixedHere;
                            var mediaFiles = FixLabels(Path.Combine(dir, "medias"), t.Name, out fixedHere);
                            if (fixedHere>0) Interlocked.Add(ref labelsFixed, fixedHere);
                            foreach (var f in mediaFiles) {
                                var mm = RxSlot.Match(Path.GetFileName(f));
                                if (!mm.Success) continue;
                                string slotFound = mm.Groups[1].Value.Trim();
                                t.Present.Add(slotFound);
                                bool isPlay = string.Equals(slotFound, "Playfield", StringComparison.OrdinalIgnoreCase);
                                bool isHelp = string.Equals(slotFound, "GameHelp", StringComparison.OrdinalIgnoreCase);
                                if ((isPlay || isHelp) && IsImageExt(Path.GetExtension(f).ToLowerInvariant())) {
                                    int w, h;
                                    if (TryImageSize(f, out w, out h) && h>0) {
                                        double ratio = (double)w/h;
                                        if (isPlay && ratio > 0.9 && ratio < 1.1) t.PlayfieldSquare = true;
                                        if (isHelp && ratio < 0.8) t.GameHelpPlayfieldFile = f;
                                    }
                                }
                            }
                            if (snap!=null) Match(t, snap); else t.MatchNote = "offline - scan only";
                            MatchCard(t);
                            results[i] = t;
                            }
                        } catch { Interlocked.Increment(ref errors); }
                        int done = Interlocked.Increment(ref doneCount);
                        long now = DateTime.UtcNow.Ticks;
                        if (done==dirs.Length || (done % 25)==0) {
                            if (now - Interlocked.Read(ref lastReport) > TimeSpan.TicksPerMillisecond*250 || done==dirs.Length) {
                                Interlocked.Exchange(ref lastReport, now);
                                int shown = done, total = dirs.Length;
                                try { BeginInvoke(new Action(()=>{
                                    if (scanning) status.Text = "Scanning " + root + " ... " + shown + " of " + total + " folders";
                                })); } catch {}
                            }
                        }
                    });
                foreach (var t in results) if (t!=null) found.Add(t);
                if (found.Count==0) loose = Directory.GetFiles(root, "*.vpx").Length;
            } catch (Exception ex) { fail = ex.Message; }
            try {
                BeginInvoke(new Action(()=>{
                    scanning = false;
                    scanBtn.Enabled = true; scanBtn.Text = "Scan";
                    downloadBtn.Enabled = true;
                    if (fail!=null) { status.Text = "Scan failed: " + fail; return; }
                    tables = found;
                    if (tables.Count==0) {
                        tableList.Nodes.Clear();
                        status.Text = loose>0
                            ? "No table folders found in " + root + ". I see " + loose + " loose .vpx files there. This tool needs the 10.9 layout: one folder per table, with the .vpx inside it. Pick the folder that contains those table folders."
                            : "No table folders found in " + root + ". Pick your Tables folder, the one that contains a folder for each table, then press Scan again.";
                    } else {
                        RefreshList();
                    }
                    if (note.Length>0) status.Text += note;
                    if (labelsFixed>0) status.Text += " Fixed " + labelsFixed + " mislabeled media files into their proper slots. Nothing deleted.";
                    if (errors>0) status.Text += " " + errors + " folders could not be read and were skipped.";
                    if (snap==null) status.Text += " Offline and no saved lists yet: local scan only, matching and downloads need internet once to save the lists.";
                }));
            } catch {}
        });
        worker.IsBackground = true;
        worker.Start();
    }

    void RefreshList() {
        if (tables.Count==0) return;
        var sel = SelectedSlots();
        var wasChecked = new HashSet<string>();
        foreach (TreeNode group in tableList.Nodes)
            foreach (TreeNode tn in group.Nodes) {
                var li = tn.Tag as ListItem;
                if (li!=null && li.Table!=null && tn.Checked) wasChecked.Add(li.Table.Folder);
            }
        var needItems = new List<TableInfo>(); var haveItems = new List<TableInfo>();
        tableList.BeginUpdate();
        try {
        tableList.Nodes.Clear();
        foreach (var t in tables) {
            t.Missing.Clear();
            foreach (var s in sel) if (!EffectiveHave(t, s)) t.Missing.Add(s);
            if (t.Missing.Count>0) needItems.Add(t); else haveItems.Add(t);
        }
        var needNode = new TreeNode("NEEDS MEDIA (" + needItems.Count + ")");
        foreach (var t in needItems) needNode.Nodes.Add(MakeTableNode(t, sel, wasChecked));
        var haveNode = new TreeNode("HAS EVERYTHING (" + haveItems.Count + ")");
        foreach (var t in haveItems) haveNode.Nodes.Add(MakeTableNode(t, sel, wasChecked));
        tableList.Nodes.AddRange(new[]{needNode, haveNode});
        needNode.Expand();
        } finally { tableList.EndUpdate(); }
        status.Text = tables.Count + " tables scanned. " + needItems.Count + " need media, " + haveItems.Count +
            " have everything selected. Open a table, check the media you want, then Download checked. Existing media is only replaced if you turn on Overwrite.";
        if (sel.Contains("InstructionCard")) {
            int foundCards = 0; foreach (var t in tables) if (t.CardFile!=null) foundCards++;
            status.Text += " InstructionCard: cards are generated from table data when you download them.";
        }
        if (sel.Contains("Playfield")) {
            int square = 0; foreach (var t in tables) if (t.PlayfieldSquare) square++;
            if (square>0) status.Text += " " + square + " tables have wheel art in the Playfield slot. Downloading their playfields moves that wheel art to (Wheel) automatically. Nothing is deleted.";
        }
    }

    TableInfo SelectedTable() {
        var node = tableList.SelectedNode; if (node==null) return null;
        while (node!=null && !(node.Tag is ListItem)) node = node.Parent;
        if (node==null) return null;
        var li = node.Tag as ListItem;
        return li==null ? null : li.Table;
    }

    string MediaField(TableInfo t, Slot sl, out string md5) {
        md5 = null;
        var snap = db;
        if (t.VpsId==null || sl.DbPath==null || snap==null) return null;
        object entry; if (!snap.Media.TryGetValue(t.VpsId, out entry)) return null;
        var cur = entry as Dictionary<string,object>; if (cur==null) return null;
        for (int i=0;i<sl.DbPath.Length-1;i++) {
            object nxt; if (!cur.TryGetValue(sl.DbPath[i], out nxt)) return null;
            cur = nxt as Dictionary<string,object>; if (cur==null) return null;
        }
        object url; if (!cur.TryGetValue(sl.DbPath[sl.DbPath.Length-1], out url)) return null;
        object m; if (cur.TryGetValue(sl.DbPath[sl.DbPath.Length-1]+"_md5", out m)) md5 = Convert.ToString(m);
        return Convert.ToString(url);
    }

    void ShowDetails() {
        detailList.Items.Clear(); preview.Image = null;
        var t = SelectedTable(); if (t==null) return;
        foreach (var s in SelectedSlots()) {
            var sl = FindSlot(s); string md5;
            string url = MediaField(t, sl, out md5);
            string fn = url==null ? "" : Path.GetFileName(new Uri(url).AbsolutePath);
            if (s=="Playfield" && t.PlayfieldSquare && !EffectiveHave(t, s)) {
                detailList.Items.Add(url!=null ? "Playfield - available online: " + fn : "Playfield - table matched, but no playfield image in the media database");
                continue;
            }
            if (s=="InstructionCard") {
                if (EffectiveHave(t, s)) detailList.Items.Add("InstructionCard - already have it");
                else if (t.VpsGame!=null) detailList.Items.Add("InstructionCard - will be generated from table data");
                else detailList.Items.Add("InstructionCard - no table match (" + t.MatchNote + ")");
                continue;
            }
            if (EffectiveHave(t, s)) { detailList.Items.Add(s + " - already have it" + (url!=null ? ", online: " + fn : "")); continue; }
            detailList.Items.Add(url!=null ? s + " - available online: " + fn :
                (t.VpsId!=null ? s + " - table matched, but no " + s + " image in the media database" : s + " - no table match (" + t.MatchNote + "), try manual match"));
        }
        if (SelectedSlots().Count==0) detailList.Items.Add("Check media on the left first.");
    }

    void PreviewSelected() {
        if ((DateTime.Now - lastPreviewClick).TotalMilliseconds < 350) return;
        lastPreviewClick = DateTime.Now;
        var t = SelectedTable(); if (t==null || detailList.SelectedIndex<0) return;
        string slotName = detailList.Items[detailList.SelectedIndex].ToString().Split(' ')[0];
        var sl = FindSlot(slotName); if (sl==null) return;
        if (sl.Name=="InstructionCard") {
            if (t.VpsGame==null) { preview.Image=null; status.Text = "No table match for " + t.Name + ", so no card can be generated."; return; }
            preview.Image = MakeCard(t);
            status.Text = "Generated instruction card preview for " + t.Name + ". Download checked saves it.";
            return;
        }
        string md5; string url = MediaField(t, sl, out md5);
        if (url==null) { preview.Image=null; status.Text = sl.Name + " for " + t.Name + " is not in the online database. Use manual match below if the table goes by another name."; return; }
        if (sl.Ext==".mp3") { preview.Image=null;
            if (playingUrl==url) { mciSendString("close sample", null, 0, IntPtr.Zero); playingUrl=null; status.Text="Audio sample stopped."; return; }
            try {
                status.Text = "Loading audio sample..."; Application.DoEvents();
                mciSendString("close sample", null, 0, IntPtr.Zero);
                var tmp = Path.Combine(Path.GetTempPath(), "vpx-sample-" + Guid.NewGuid().ToString("N") + ".mp3");
                using (var wc = new WebClient()) wc.DownloadFile(url, tmp);
                mciSendString("close sample", null, 0, IntPtr.Zero);
                mciSendString("open \"" + tmp + "\" type mpegvideo alias sample", null, 0, IntPtr.Zero);
                mciSendString("play sample", null, 0, IntPtr.Zero);
                playingUrl = url; status.Text = "Playing sample: " + Path.GetFileName(new Uri(url).AbsolutePath) + ". Click it again to stop, click another to switch.";
            } catch { status.Text = "Could not play that audio sample."; }
            return; }
        try {
            using (var wc = new WebClient()) {
                var bytes = wc.DownloadData(url);
                using (var ms = new MemoryStream(bytes)) preview.Image = Image.FromStream(ms);
            }
        } catch { preview.Image = null; }
    }

    static string Md5Hex(byte[] data) {
        using (var md5 = MD5.Create()) {
            var sb = new StringBuilder();
            foreach (var b in md5.ComputeHash(data)) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }
    }

    static bool ValidMedia(byte[] b, string ext) {
        if (b==null || b.Length<12) return false;
        if (ext==".mp3") return (b[0]==0x49 && b[1]==0x44 && b[2]==0x33) || (b[0]==0xFF && (b[1]&0xE0)==0xE0);
        bool png = b[0]==0x89 && b[1]==0x50 && b[2]==0x4E && b[3]==0x47;
        bool jpg = b[0]==0xFF && b[1]==0xD8 && b[2]==0xFF;
        bool webp = b[0]==0x52 && b[1]==0x49 && b[2]==0x46 && b[3]==0x46 && b[8]==0x57 && b[9]==0x45 && b[10]==0x42 && b[11]==0x50;
        bool gif = b[0]==0x47 && b[1]==0x49 && b[2]==0x46;
        return png || jpg || webp || gif;
    }

    void ManualSearch() {
        manualList.Items.Clear();
        string q = Norm(manualBox.Text);
        var snap = db;
        if (q.Length==0 || snap==null) { status.Text="Scan first, then type a table name to search."; return; }
        int shown=0;
        foreach (var e in snap.Entries) {
            var g = e.Game; string gn = e.Name;
            if (!e.NormName.Contains(q)) continue;
            string manu = g.ContainsKey("manufacturer") ? Convert.ToString(g["manufacturer"]) : "";
            string yr = g.ContainsKey("year") ? Convert.ToString(g["year"]) : "";
            manualList.Items.Add(gn + " (" + manu + " " + yr + ")  [" + Convert.ToString(g["id"]) + "]");
            if (++shown>=50) break;
        }
        status.Text = shown==0 ? "No tables found for that name." : shown + " found. Click the right one to match the selected table.";
    }

    void ManualPreview() {
        // Single click on a candidate: preview its media right away.
        var t = SelectedTable();
        if (t==null || manualList.SelectedItem==null) return;
        var m = Regex.Match(manualList.SelectedItem.ToString(), @"\[([^\]]+)\]$");
        if (!m.Success) return;
        t.VpsId = m.Groups[1].Value; t.MatchNote = "manual match"; t.VpsGame=null; var snap=db; Dictionary<string,object> found; if (snap!=null && snap.ById.TryGetValue(t.VpsId, out found)) t.VpsGame=found;
        ShowDetails();
        if (detailList.Items.Count>0) { detailList.SelectedIndex = 0; PreviewSelected(); }
    }

    void ManualPick() {
        var t = SelectedTable();
        if (t==null || manualList.SelectedItem==null) { status.Text="Select a table in the middle first."; return; }
        string line = manualList.SelectedItem.ToString();
        var m = Regex.Match(line, @"\[([^\]]+)\]$");
        if (!m.Success) return;
        t.VpsId = m.Groups[1].Value; t.MatchNote = "manual match"; t.VpsGame=null; var snap=db; Dictionary<string,object> found; if (snap!=null && snap.ById.TryGetValue(t.VpsId, out found)) t.VpsGame=found;
        status.Text = "Matched " + t.Name + " to " + line + ". Its missing media now shows availability above.";
        ShowDetails();
    }

    string GameField(TableInfo t, string key) {
        if (t.VpsGame==null || !t.VpsGame.ContainsKey(key) || t.VpsGame[key]==null) return "";
        var v = t.VpsGame[key];
        var list = v as System.Collections.IList;
        if (list!=null) {
            var parts = new List<string>();
            foreach (var item in list) parts.Add(Convert.ToString(item));
            return string.Join(", ", parts.ToArray());
        }
        return Convert.ToString(v);
    }

    Bitmap MakeCard(TableInfo t) {
        // Apron-style info card drawn from real VPS table data.
        // No rules text invented, facts only.
        var bmp = new Bitmap(1040, 480);
        using (var g = Graphics.FromImage(bmp)) {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Color.FromArgb(245,240,225));
            using (var pen = new Pen(Color.FromArgb(30,30,30), 6)) g.DrawRectangle(pen, 12, 12, 1016, 456);
            using (var pen = new Pen(Color.FromArgb(0,160,170), 3)) g.DrawRectangle(pen, 26, 26, 988, 428);
            string title = GameField(t,"name").ToUpperInvariant();
            if (title.Length==0) title = t.Name.ToUpperInvariant();
            using (var titleFont = new Font("Segoe UI", title.Length>22 ? 44f : 58f, FontStyle.Bold))
            using (var brush = new SolidBrush(Color.FromArgb(20,20,20))) {
                var fmt = new StringFormat { Alignment = StringAlignment.Center };
                g.DrawString(title, titleFont, brush, new RectangleF(40,36,960,150), fmt);
            }
            var lines = new List<string>();
            string manu = GameField(t,"manufacturer"), year = GameField(t,"year");
            if (manu.Length>0 || year.Length>0) lines.Add((manu + "  " + year).Trim());
            string designers = GameField(t,"designers");
            if (designers.Length>0) lines.Add("Designer: " + designers);
            string theme = GameField(t,"theme");
            if (theme.Length>0) lines.Add("Theme: " + theme);
            string players = GameField(t,"players");
            if (players.Length>0) lines.Add("Players: " + players);
            string type = GameField(t,"type");
            if (type.Length>0) lines.Add("Type: " + type);
            using (var lineFont = new Font("Segoe UI", 34f))
            using (var brush = new SolidBrush(Color.FromArgb(45,45,45))) {
                var fmt = new StringFormat { Alignment = StringAlignment.Center };
                float y = 205f;
                foreach (var line in lines) { g.DrawString(line, lineFont, brush, new RectangleF(40,y,960,52), fmt); y += 52f; }
            }
        }
        return bmp;
    }

    void DownloadChecked() {
        var jobs = new List<KeyValuePair<TableInfo,string>>();
        foreach (TreeNode group in tableList.Nodes)
            foreach (TreeNode tn in group.Nodes) {
                var li = tn.Tag as ListItem; if (li==null || li.Table==null) continue;
                foreach (TreeNode leaf in tn.Nodes)
                    if (leaf.Checked) jobs.Add(new KeyValuePair<TableInfo,string>(li.Table, leaf.Tag as string));
            }
        if (jobs.Count==0) { status.Text = "Open a table and check at least one media item first."; return; }
        int done=0, skipped=0, failed=0;
        foreach (var job in jobs) {
            var t = job.Key; var s = job.Value;
            {
                var sl = FindSlot(s); string md5;
                if (sl.Name=="InstructionCard") {
                    if (t.VpsGame==null) { skipped++; continue; }
                    var medias2 = Path.Combine(t.Folder, "medias");
                    var dest2 = Path.Combine(medias2, "(InstructionCard) " + t.Name + ".png");
                    bool taken2 = false;
                    if (Directory.Exists(medias2))
                        foreach (var f in Directory.GetFiles(medias2)) {
                            var mm2 = Regex.Match(Path.GetFileName(f), @"^\(([^)]+)\)");
                            if (mm2.Success && string.Equals(mm2.Groups[1].Value.Trim(), "InstructionCard", StringComparison.OrdinalIgnoreCase)) taken2 = true;
                        }
                    if ((taken2 || File.Exists(dest2)) && !overwriteBox.Checked) { skipped++; continue; }
                    try {
                        status.Text = "Generating instruction card for " + t.Name + "..."; Application.DoEvents();
                        byte[] bytes2;
                        using (var card = MakeCard(t))
                        using (var ms = new MemoryStream()) { card.Save(ms, System.Drawing.Imaging.ImageFormat.Png); bytes2 = ms.ToArray(); }
                        Directory.CreateDirectory(medias2);
                        if (overwriteBox.Checked && backupBox.Checked && File.Exists(dest2)) {
                            var backupDir2 = Path.Combine(medias2, "backup");
                            Directory.CreateDirectory(backupDir2);
                            File.Copy(dest2, Path.Combine(backupDir2,
                                Path.GetFileNameWithoutExtension(dest2) + ".bak-" +
                                DateTime.Now.ToString("yyyyMMdd-HHmmss") + Path.GetExtension(dest2)), true);
                        }
                        using (var fs2 = new FileStream(dest2, overwriteBox.Checked ? FileMode.Create : FileMode.CreateNew)) fs2.Write(bytes2, 0, bytes2.Length);
                        t.Present.Add("InstructionCard"); done++;
                    } catch { failed++; }
                    continue;
                }
                if (sl.Name=="Playfield" && t.GameHelpPlayfieldFile!=null && File.Exists(t.GameHelpPlayfieldFile)) {
                    // Legacy (GameHelp) playfield moves to (Playfield).
                    // Wheel art in the way moves to (Wheel) first.
                    var medias0 = Path.Combine(t.Folder, "medias");
                    if (t.PlayfieldSquare && Directory.Exists(medias0)) {
                        foreach (var f in Directory.GetFiles(medias0)) {
                            var mm0 = Regex.Match(Path.GetFileName(f), @"^\(Playfield\)\s*(.*)$", RegexOptions.IgnoreCase);
                            if (!mm0.Success) continue;
                            bool square0=false;
                            int iw0, ih0; if (TryImageSize(f, out iw0, out ih0) && ih0>0) { double ratio=(double)iw0/ih0; square0 = ratio>0.9 && ratio<1.1; }
                            if (!square0) continue;
                            string wheelDest0 = Path.Combine(medias0, "(Wheel) " + mm0.Groups[1].Value);
                            if (!File.Exists(wheelDest0)) { try { File.Move(f, wheelDest0); t.Present.Add("Wheel"); } catch {} }
                        }
                        t.PlayfieldSquare = false;
                    }
                    string playDest = Path.Combine(medias0, "(Playfield) " + t.Name + Path.GetExtension(t.GameHelpPlayfieldFile).ToLowerInvariant());
                    if (!File.Exists(playDest)) {
                        try {
                            File.Move(t.GameHelpPlayfieldFile, playDest);
                            t.Present.Add("Playfield"); t.GameHelpPlayfieldFile=null; done++;
                            continue;
                        } catch { failed++; continue; }
                    }
                }
                string url = MediaField(t, sl, out md5);
                if (url==null || md5==null) { skipped++; continue; }
                string destSlot = sl.Name;
                var medias = Path.Combine(t.Folder, "medias");
                if (sl.Name=="Playfield" && t.PlayfieldSquare && Directory.Exists(medias)) {
                    // Wheel art in the Playfield slot moves to (Wheel)
                    // on its own. No button, no choice, nothing deleted.
                    foreach (var f in Directory.GetFiles(medias)) {
                        var mm = Regex.Match(Path.GetFileName(f), @"^\(Playfield\)\s*(.*)$", RegexOptions.IgnoreCase);
                        if (!mm.Success) continue;
                        string ext = Path.GetExtension(f).ToLowerInvariant();
                        if (ext!=".png" && ext!=".jpg" && ext!=".jpeg" && ext!=".webp" && ext!=".gif") continue;
                        bool square=false;
                        int iw, ih; if (TryImageSize(f, out iw, out ih) && ih>0) { double ratio=(double)iw/ih; square = ratio>0.9 && ratio<1.1; }
                        if (!square) continue;
                        string wheelDest = Path.Combine(medias, "(Wheel) " + mm.Groups[1].Value);
                        if (!File.Exists(wheelDest)) {
                            try { File.Move(f, wheelDest); t.Present.Add("Wheel"); } catch {}
                        }
                    }
                    t.PlayfieldSquare = false;
                }
                var dest = Path.Combine(medias, "(" + destSlot + ") " + t.Name + sl.Ext);
                if (File.Exists(dest) && !overwriteBox.Checked) { skipped++; continue; }
                try {
                    status.Text = "Downloading " + sl.Name + " for " + t.Name + (destSlot!=sl.Name ? " (saving as " + destSlot + ")" : "") + "..."; Application.DoEvents();
                    byte[] bytes;
                    using (var wc = new WebClient()) bytes = wc.DownloadData(url);
                    if (Md5Hex(bytes) != md5.ToLowerInvariant())
                        throw new Exception("checksum mismatch");
                    if (!ValidMedia(bytes, sl.Ext))
                        throw new Exception("invalid media content");
                    Directory.CreateDirectory(medias);
                    bool slotTaken = false;
                    foreach (var f in Directory.GetFiles(medias)) {
                        var mm = Regex.Match(Path.GetFileName(f), @"^\(([^)]+)\)");
                        if (mm.Success && string.Equals(mm.Groups[1].Value.Trim(), destSlot, StringComparison.OrdinalIgnoreCase)) slotTaken = true;
                    }
                    if ((slotTaken || File.Exists(dest)) && !overwriteBox.Checked) { skipped++; continue; }
                    if (overwriteBox.Checked && backupBox.Checked && File.Exists(dest)) {
                        var backupDir = Path.Combine(medias, "backup");
                        Directory.CreateDirectory(backupDir);
                        File.Copy(dest, Path.Combine(backupDir,
                            Path.GetFileNameWithoutExtension(dest) + ".bak-" +
                            DateTime.Now.ToString("yyyyMMdd-HHmmss") + Path.GetExtension(dest)), true);
                    }
                    using (var fs = new FileStream(dest, overwriteBox.Checked ? FileMode.Create : FileMode.CreateNew)) fs.Write(bytes, 0, bytes.Length);
                    t.Present.Add(destSlot); done++;
                } catch { failed++; }
            }
        }
        RefreshList();
        status.Text = "Done. " + done + " downloaded and verified, " + skipped +
            " skipped (already there or not in database), " + failed + " failed." +
            (overwriteBox.Checked ? " Overwrite was on." : " Nothing was overwritten.");
    }
}
