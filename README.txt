VPXVRC Media Grabber

Version 1.3.4

A self-made project by Spacegoogie.

YouTube: https://www.youtube.com/@VPXVRC
Reddit: https://www.reddit.com/r/VPXVRC/

Super simple, very effective, no complicated setup. This is the easiest thing you could possibly use. It grabs the basic media your tables are
missing and puts it in the correct folder, named the 10.9 way.

Finds missing frontend media for your Visual Pinball X 10.9 tables and
downloads it into each table's own medias folder:
(Wheel) Table Name.png, (Backglass) Table Name.png, and so on.

How to use

1. Code -> Download ZIP, extract it.
2. Run `Start.cmd`. The first time it builds the program, no install.
   After that, Start or VPXVRC-Media-Grabber both launch it straight away.
3. Folder should say `C:\VPX\Tables`, or Browse to yours. Press Scan.
   The folder is remembered for next time.
   First scan downloads the table and media lists once and saves them
   beside the program (vpsdb.json and vpinmdb.json). After that Scan
   uses the saved lists instantly. Lists older than a day refresh in
   the background without holding up your scan, and the Refresh lists
   button forces a refresh any time. Scan shows a running count
   while it works, and the window stays responsive.
4. Open NEEDS MEDIA, open a table, check the media you want.
   Find table jumps straight to a table by name.
   Select all available checks every missing item the database has.
5. Click a media line to preview it. Audio plays, click again to stop,
   click a different one to switch.
6. Press Download checked.

Media it can grab

Wheel, Playfield, Backglass, ScoreView, GameInfo, Audio.
Only media with a real online source is listed.
Media comes from the public VPinMediaDB database, matched through the
Virtual Pinball Spreadsheet database. Every download is checksum-verified
before it is saved.

Manual match

If a table name does not match, or matches more than one game, select the
table, type a name in Manual match, Search, and click the right result.
Its media previews right away, and that match is used for downloading.

Safety

Nothing is downloaded until you check media and press Download
checked. Scan fixes mislabeled media automatically, see below.
Ambiguous matches are never downloaded automatically.
Existing media is never replaced unless you turn on
Overwrite existing media, which is off by default.
Back up before overwrite is on by default: when overwrite replaces a
file, the old one is copied first into a `backup` folder inside that
table's `medias` folder, with a date stamp on the name.

Playfield note

Proper slots, no tricks. Wheel art is (Wheel), playfield is
(Playfield), backglass is (Backglass), flyer is (GameInfo),
instruction card is (InstructionCard). Scan fixes mislabeled
files on its own: square wheel art in (Playfield) moves to
(Wheel), portrait playfields in (GameHelp) move to (Playfield),
bare slot names get the table name added. If the proper slot is
already taken, the duplicate moves into a backup folder inside
that table's medias folder. Nothing is deleted.

HAS EVERYTHING tables open up too now. Open one and you can see
the media it already has.

Instruction cards

There is no instruction card download source in the grabber
right now, so InstructionCard is not listed. The slot itself is
real: a card file named (InstructionCard) Table Name.png in a
table's medias folder shows in themes that read that slot.

New in 1.0.5: table matching ignores spacing differences, so AbraCaDabra matches Abra Ca Dabra automatically instead of needing manual match.

New in 1.0.6: the Save playfield as (GameHelp) checkbox is gone. If a table has square wheel art in the Playfield slot, real playfields save as (GameHelp) automatically and the wheel art is never touched. Normal tables save playfields as (Playfield).

New in 1.0.7: changing the media checkboxes refreshes the detail pane, so it never shows a slot you unchecked.

New in 1.0.8: smarter table matching. Edition and author words in folder names no longer break the match, so tables like AC-DC LUCI Premium VR match AC/DC (LUCI Premium) automatically. Genuinely ambiguous tables still never download on their own.

New in 1.0.9: instruction cards save as (InstructionCard) files, their own slot. Backglass art is never touched and no longer counts as already having a card.

New in 1.1.0: proper slots everywhere. Wheel art is (Wheel), playfield is (Playfield), flyer is (GameInfo), instruction card is (InstructionCard). If your wheel art is named (Playfield), press Rename wheel art to (Wheel) after Scan. It renames only square wheel art files, deletes nothing, and skips tables that already have a (Wheel) file.

New in 1.1.1: no rename button. If wheel art sits in the Playfield slot, downloading that table's playfield moves the wheel art to (Wheel) automatically. Nothing is deleted, nothing to figure out.

New in 1.1.2: layout fix, the instruction cards folder box no longer gets cut off at the bottom.

New in 1.1.3: top buttons resized so Download checked no longer gets cut off.

New in 1.1.4: legacy (GameHelp) playfield images from earlier builds move to (Playfield) automatically when you download playfields. Portrait GameHelp images only, cards are landscape and stay put. Nothing is deleted.

New in 1.1.5: instruction cards folder box dropped down to sit right under its label.

New in 1.2.0: instruction cards folder box removed, it confused people and the card pack never downloaded. Scan now fixes mislabeled media automatically: square wheel art in (Playfield) moves to (Wheel), portrait playfields in (GameHelp) move to (Playfield), bare slot names get the table name added. Nothing deleted, nothing overwritten. To redownload media you already have, turn on Overwrite existing media, then Select all available includes it.

New in 1.2.1: duplicate slot fix. If square wheel art in (Playfield) could not move to (Wheel) because a (Wheel) file was already there, it used to stay in the Playfield slot forever and fight the real playfield. Now Scan moves that duplicate into medias\backup, nothing deleted, so each slot holds one file. Same for portrait (GameHelp) playfields when (Playfield) is already taken. InstructionCard removed from the media list until it has a real download source, no dead checkbox.

New in 1.3.0: InstructionCard is back and it generates cards. Check InstructionCard, Select all available, Download checked, and every matched table gets an apron-style info card drawn from real table data: name, manufacturer, year, designer, theme, players. No rules text invented. Click a card in the detail list to preview it first.

New in 1.3.1: InstructionCard removed, generated cards were not real apron cards. Detail wording fixed: table matched but no image in the media database now says exactly that, instead of the confusing not in database (matched).

New in 1.3.2: scan matching learned the manual search trick. If a database title sits inside your folder name, scan matches it on its own when manufacturer/year make one winner clear. Fewer tables that only show up when you search by hand.

New in 1.3.3: fast scans. The table and media lists are saved beside
the program after the first download, so Scan no longer waits on a
big download every launch. Saved lists under a day old are used as-is,
older lists refresh in the background while you work, and the new
Refresh lists button updates them on demand. If a refresh fails, the
saved lists keep working. Upgrading: extract this into a fresh folder
(or delete the old VPXVRC-Media-Grabber.exe first), because Start.cmd
launches an existing exe instead of rebuilding it.

New in 1.3.4: scan itself is fast now, not just the lists. Table
matching uses a lookup index built once from the saved lists instead
of searching the whole database again for every table, image sizes
are read from file headers instead of opening every picture, folders
are scanned a few at a time in the background, and the status line
counts folders as they finish. Same matching, same proper-slot
fixes, nothing deleted. Upgrading: extract this into a fresh folder
(or delete the old VPXVRC-Media-Grabber.exe first), because Start.cmd
launches an existing exe instead of rebuilding it. Your saved lists
(vpsdb.json and vpinmdb.json) can be copied over, or the first scan
downloads them once again.
