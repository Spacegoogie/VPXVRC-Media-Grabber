using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;

// VPXVRC Media Grabber 1.0.1 - Spacegoogie / VPXVRC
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
    public HashSet<string> Present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public List<string> Missing = new List<string>();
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
    ListBox detailList; PictureBox preview; Label status; TextBox manualBox; ListBox manualList; string playingUrl; DateTime lastPreviewClick; CheckBox overwriteBox; CheckBox backupBox; Button scanBtn, downloadBtn;
    List<TableInfo> tables = new List<TableInfo>();
    Dictionary<string,object> mediaDb;
    List<Dictionary<string,object>> vpsDb;

    public MainForm() {
        Text = "VPXVRC Media Grabber 1.0.1";
        Width = 1180; Height = 890;
        BackColor = Color.FromArgb(24, 18, 43);
        Font = new Font("Segoe UI", 10f);
        folderBox = new TextBox { Left=10, Top=10, Width=820, Text=@"C:\VPX\Tables" };
        try { var sf = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.txt");
              if (File.Exists(sf)) { var saved = File.ReadAllText(sf).Trim();
                  if (saved.Length>0) folderBox.Text = saved; } } catch {}
        var browse = new Button { Left=840, Top=8, Width=90, Text="Browse..." };
        browse.Click += (s,e)=>{ using(var d=new FolderBrowserDialog()){ if(d.ShowDialog()==DialogResult.OK) folderBox.Text=d.SelectedPath; } };
        scanBtn = new Button { Left=940, Top=8, Width=100, Text="Scan" };
        scanBtn.Click += (s,e)=>{ try { File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.txt"), folderBox.Text); } catch {} Scan(); };
        downloadBtn = new Button { Left=1050, Top=8, Width=110, Text="Download checked" };
        downloadBtn.Click += (s,e)=>DownloadChecked();
        var slotLabel = new Label { Left=10, Top=42, Width=200, Text="Media to check:" };
        slotList = new CheckedListBox { Left=10, Top=64, Width=200, Height=670, CheckOnClick=true };
        foreach (var sl in Slots) slotList.Items.Add(sl.Name, sl.Name=="Wheel");
        slotList.ItemCheck += (s,e)=>BeginInvoke(new Action(RefreshList));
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
                        bool avail = sl!=null && MediaField(li.Table, sl, out md5)!=null;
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
        overwriteBox = new CheckBox { Left=20, Top=742, Width=200, Height=28, Text="Overwrite existing media", Padding=new Padding(4,0,0,0) };
        backupBox = new CheckBox { Left=20, Top=764, Width=200, Height=28, Text="Back up before overwrite", Checked=true, Padding=new Padding(4,0,0,0) };
        var manualLabel = new Label { Left=690, Top=544, Width=460, Text="Manual match (type a table name, click a result):" };
        manualBox = new TextBox { Left=690, Top=566, Width=360 };
        var manualBtn = new Button { Left=1058, Top=564, Width=92, Text="Search" };
        manualList = new ListBox { Left=690, Top=594, Width=460, Height=170 };
        manualBtn.Click += (s,e)=>ManualSearch();
        manualBox.KeyDown += (s,e)=>{ if (e.KeyCode==Keys.Enter) ManualSearch(); };
        manualList.DoubleClick += (s,e)=>ManualPick();
        manualList.SelectedIndexChanged += (s,e)=>ManualPreview();
        status = new Label { Left=10, Top=806, Width=1140, Height=40, Text="Pick your Tables folder and press Scan. Nothing is downloaded or changed until you check tables and press Download checked. Existing media is only replaced if you turn on Overwrite." };
        Controls.AddRange(new Control[]{folderBox,browse,scanBtn,downloadBtn,slotLabel,slotList,tableLabel,tableList,detailLabel,detailList,preview,status,overwriteBox,backupBox,searchBox,searchLabel,selectAllBtn,manualLabel,manualBox,manualBtn,manualList});
        var panel = Color.FromArgb(38, 30, 64);
        var ink = Color.FromArgb(240, 238, 255);
        var accent = Color.FromArgb(124, 92, 255);
        foreach (Control c in Controls) { c.ForeColor = ink; }
        folderBox.BackColor = panel; folderBox.BorderStyle = BorderStyle.FixedSingle;
        slotList.BackColor = panel; detailList.BackColor = panel;
        tableList.BackColor = panel; tableList.ForeColor = ink; tableList.LineColor = accent;
        preview.BackColor = panel; manualBox.BackColor = panel; searchBox.BackColor = panel; manualList.BackColor = panel;
        foreach (var b in new[]{browse, scanBtn, downloadBtn, manualBtn, selectAllBtn}) {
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

    static string Norm(string s) {
        if (s==null) return "";
        s = s.ToLowerInvariant().Replace("_", " ").Replace("-", " ");
        s = Regex.Replace(s, @"\([^)]*\)", " ");
        s = Regex.Replace(s, @"\[[^\]]*\]", " ");
        s = Regex.Replace(s, @"\b(vpw|remastered|vr room|vrroom|vr|mr|dt|fs|le|pro|premium|limited edition|original|mod|mega|360|conversion|hybrid room|best dmd|bg not working|with vr|ext2k|jp|g5k|nfozzy|fleep|teisen|tombg|lw|bw|automaticos)\b", " ");
        s = Regex.Replace(s, @"\bv?\d+(\.\d+)+\b", " ");
        s = Regex.Replace(s, @"\bv\d+\b", " ");
        s = Regex.Replace(s, @"\bver\d+(\.\d+)*\b", " ");
        s = Regex.Replace(s, @"[^a-z0-9]+", " ");
        s = Regex.Replace(s, @"\s+", " ").Trim();
        var art = Regex.Match(s, @"^(.*) (the|a|an)$");
        if (art.Success) s = art.Groups[2].Value + " " + art.Groups[1].Value;
        return s;
    }

    void EnsureDbs() {
        if (vpsDb!=null && mediaDb!=null) return;
        status.Text = "Downloading table and media lists... this may take a while, please be patient."; Application.DoEvents();
        var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        using (var wc = new WebClient()) {
            var vpsJson = wc.DownloadString(VpsUrl);
            var arr = ser.DeserializeObject(vpsJson) as object[];
            vpsDb = new List<Dictionary<string,object>>();
            foreach (var o in arr) vpsDb.Add(o as Dictionary<string,object>);
            mediaDb = ser.DeserializeObject(wc.DownloadString(MediaUrl)) as Dictionary<string,object>;
        }
    }

    void Match(TableInfo t) {
        // Folder like "Bad Cats (Williams 1989) Remastered": title comes
        // before the manufacturer/year block, author junk after it.
        string name = t.Name; string manu=null; string year=null;
        var m = Regex.Match(name, @"\(([^()]*?)\s*(\d{4})\)");
        if (m.Success) {
            manu = Regex.Replace(m.Groups[1].Value, @"([a-zA-Z])(\d)", "$1 $2");
            year = m.Groups[2].Value;
            name = name.Substring(0, m.Index);
            if (Norm(name).Length==0) name = t.Name.Replace(m.Value, " ");
        }
        string want = Norm(name);
        var hits = new List<Dictionary<string,object>>();
        foreach (var g in vpsDb) {
            string gn = g.ContainsKey("name") ? Convert.ToString(g["name"]) : "";
            if (Norm(gn) == want) hits.Add(g);
        }
        if (hits.Count>1 && (manu!=null || year!=null)) {
            var scored = new List<Dictionary<string,object>>();
            int best = -1;
            foreach (var g in hits) {
                int score = 0;
                if (manu!=null && g.ContainsKey("manufacturer") &&
                    Norm(Convert.ToString(g["manufacturer"])) == Norm(manu)) score++;
                if (year!=null && g.ContainsKey("year") &&
                    Convert.ToString(g["year"]) == year) score++;
                if (score>best) { best=score; scored.Clear(); scored.Add(g); }
                else if (score==best) scored.Add(g);
            }
            if (best>0) hits = scored;
        }
        if (hits.Count==1) { t.VpsId = Convert.ToString(hits[0]["id"]); t.MatchNote="matched"; }
        else if (hits.Count>1) { t.VpsId=null; t.MatchNote="ambiguous match ("+hits.Count+") - not downloaded"; }
        else { t.VpsId=null; t.MatchNote="no VPS match"; }
    }

    void Scan() {
        try {
            bool online = true;
            try { EnsureDbs(); } catch { online = false; }
            tables.Clear();
            var dirs = Directory.GetDirectories(folderBox.Text);
            Array.Sort(dirs);
            foreach (var dir in dirs) {
                if (Directory.GetFiles(dir, "*.vpx").Length==0) continue;
                var t = new TableInfo { Folder=dir, Name=Path.GetFileName(dir) };
                var medias = Path.Combine(dir, "medias");
                if (Directory.Exists(medias)) {
                    foreach (var f in Directory.GetFiles(medias)) {
                        var mm = Regex.Match(Path.GetFileName(f), @"^\(([^)]+)\)");
                        if (mm.Success) t.Present.Add(mm.Groups[1].Value.Trim());
                    }
                }
                if (online) Match(t); else t.MatchNote = "offline - scan only";
                tables.Add(t);
            }
            RefreshList();
            if (!online) status.Text += " Offline: local scan only, matching and downloads need internet.";
        } catch (Exception ex) { status.Text = "Scan failed: " + ex.Message; }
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
        tableList.Nodes.Clear();
        var needItems = new List<TableInfo>(); var haveItems = new List<TableInfo>();
        foreach (var t in tables) {
            t.Missing.Clear();
            foreach (var s in sel) if (!t.Present.Contains(s)) t.Missing.Add(s);
            if (t.Missing.Count>0) needItems.Add(t); else haveItems.Add(t);
        }
        var needNode = new TreeNode("NEEDS MEDIA (" + needItems.Count + ")");
        foreach (var t in needItems) {
            var tn = new TreeNode(t.Name) { Tag = new ListItem(t, t.Name) };
            foreach (var slotName in sel) {
                bool have = t.Present.Contains(slotName);
                tn.Nodes.Add(new TreeNode(have ? slotName + " (already have)" : slotName) { Tag = slotName });
            }
            if (wasChecked.Contains(t.Folder)) { tn.Checked=true; foreach (TreeNode leaf in tn.Nodes) leaf.Checked=true; }
            needNode.Nodes.Add(tn);
        }
        var haveNode = new TreeNode("HAS EVERYTHING (" + haveItems.Count + ")");
        foreach (var t in haveItems) haveNode.Nodes.Add(new TreeNode(t.Name) { Tag = new ListItem(t, t.Name) });
        tableList.Nodes.Add(needNode);
        tableList.Nodes.Add(haveNode);
        needNode.Expand();
        status.Text = tables.Count + " tables scanned. " + needItems.Count + " need media, " + haveItems.Count +
            " have everything selected. Open a table, check the media you want, then Download checked. Existing media is only replaced if you turn on Overwrite.";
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
        if (t.VpsId==null || sl.DbPath==null || mediaDb==null) return null;
        object entry; if (!mediaDb.TryGetValue(t.VpsId, out entry)) return null;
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
            if (t.Present.Contains(s)) { detailList.Items.Add(s + " - already have it" + (url!=null ? ", online: " + fn : "")); continue; }
            detailList.Items.Add(url!=null ? s + " - available online: " + fn :
                (!sl.Downloadable ? s + " - scan only, no download source yet" : s + " - not in database (" + t.MatchNote + ")"));
        }
        if (SelectedSlots().Count==0) detailList.Items.Add("Check media on the left first.");
    }

    void PreviewSelected() {
        if ((DateTime.Now - lastPreviewClick).TotalMilliseconds < 350) return;
        lastPreviewClick = DateTime.Now;
        var t = SelectedTable(); if (t==null || detailList.SelectedIndex<0) return;
        string slotName = detailList.Items[detailList.SelectedIndex].ToString().Split(' ')[0];
        var sl = FindSlot(slotName); if (sl==null) return;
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
        if (q.Length==0 || vpsDb==null) { status.Text="Scan first, then type a table name to search."; return; }
        int shown=0;
        foreach (var g in vpsDb) {
            string gn = g.ContainsKey("name") ? Convert.ToString(g["name"]) : "";
            if (!Norm(gn).Contains(q)) continue;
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
        t.VpsId = m.Groups[1].Value; t.MatchNote = "manual match";
        ShowDetails();
        if (detailList.Items.Count>0) { detailList.SelectedIndex = 0; PreviewSelected(); }
    }

    void ManualPick() {
        var t = SelectedTable();
        if (t==null || manualList.SelectedItem==null) { status.Text="Select a table in the middle first."; return; }
        string line = manualList.SelectedItem.ToString();
        var m = Regex.Match(line, @"\[([^\]]+)\]$");
        if (!m.Success) return;
        t.VpsId = m.Groups[1].Value; t.MatchNote = "manual match";
        status.Text = "Matched " + t.Name + " to " + line + ". Its missing media now shows availability above.";
        ShowDetails();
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
                string url = MediaField(t, sl, out md5);
                if (url==null || md5==null) { skipped++; continue; }
                var medias = Path.Combine(t.Folder, "medias");
                var dest = Path.Combine(medias, "(" + sl.Name + ") " + t.Name + sl.Ext);
                if (File.Exists(dest) && !overwriteBox.Checked) { skipped++; continue; }
                try {
                    status.Text = "Downloading " + sl.Name + " for " + t.Name + "..."; Application.DoEvents();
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
                        if (mm.Success && string.Equals(mm.Groups[1].Value.Trim(), sl.Name, StringComparison.OrdinalIgnoreCase)) slotTaken = true;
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
                    t.Present.Add(sl.Name); done++;
                } catch { failed++; }
            }
        }
        RefreshList();
        status.Text = "Done. " + done + " downloaded and verified, " + skipped +
            " skipped (already there or not in database), " + failed + " failed." +
            (overwriteBox.Checked ? " Overwrite was on." : " Nothing was overwritten.");
    }
}
