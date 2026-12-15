VPXVRC Media Grabber

Version 1.0.1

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
   Downloading the table and media lists may take a while, please be patient.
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

Nothing is downloaded or changed until you check media and press
Download checked. Ambiguous matches are never downloaded automatically.
Existing media is never replaced unless you turn on
Overwrite existing media, which is off by default.
Back up before overwrite is on by default: when overwrite replaces a
file, the old one is copied first into a `backup` folder inside that
table's `medias` folder, with a date stamp on the name.
