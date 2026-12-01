<p align="center">
  <img src="Muxarr.Web/wwwroot/favicon.svg" alt="Remuxarr" width="120"/>
</p>

# Remuxarr

Remuxarr cleans up the audio and subtitle tracks of a media library: it removes the tracks you never use,
orders them, sets the default and forced flags and writes consistent track names. It remuxes with
**mkvmerge** (MKV) or **ffmpeg** stream copy (MP4), so nothing is re-encoded. It hooks into Sonarr and
Radarr for the original language and converts new imports as they arrive.

It is one of a set of homelab apps that share a look and code ([arrkit](https://github.com/yannb2/arrkit)):
[Ripparr](https://github.com/yannb2/ripparr), [Specarr](https://github.com/yannb2/specarr),
[Salvarr](https://github.com/yannb2/salvarr), [Scratcharr](https://github.com/yannb2/scratcharr) and
[Spinarr](https://github.com/yannb2/spinarr).

## Where it comes from

Remuxarr started as a fork of [Muxarr](https://github.com/KirovAir/muxarr) by KirovAir and its
contributors, and keeps their code under the same licence, GPL-3.0 (see [LICENSE](LICENSE.md)).
It no longer follows Muxarr: it has its own name, image and version numbers (from 1.0.0), and the
changes since the fork are in this repository's history. Thanks to the Muxarr authors for the base.

Some names stay as they were so an existing install keeps working:

- the database is still `muxarr.db` in `/config`, and the per-folder track name backup is still the
  hidden `.muxarr-tracks.json`;
- `MUXARR__AUTH__RESET` and `Muxarr__Updates__Enabled` still work next to the new
  `REMUXARR__AUTH__RESET` and `Remuxarr__Updates__Enabled`;
- the webhook it adds to Sonarr and Radarr is now called "Remuxarr"; an old "Muxarr" one is found
  and replaced, not doubled;
- the .NET projects are still `Muxarr.Core`, `Muxarr.Data`, `Muxarr.Web` and `Muxarr.Tests`;
- the port is still 8183.

## Quick start

```yaml
services:
  remuxarr:
    image: ghcr.io/yannb2/remuxarr:dev
    container_name: remuxarr
    environment:
      - TZ=America/Toronto
      - PUID=1000
      - PGID=1000
    volumes:
      - /path/to/appdata:/config
      - /movies:/movies
      - /tv:/tv
    ports:
      - 8183:8183
    restart: unless-stopped
```

Every push to `master` builds `ghcr.io/yannb2/remuxarr:dev` (amd64 and arm64). A published GitHub
release also tags `latest` and the version number. Docker Hub is skipped unless the
`DOCKERHUB_USERNAME` and `DOCKERHUB_TOKEN` secrets are set.

Open `http://your-ip:8183`; the setup wizard sets a login (optional), connects Sonarr and Radarr
(optional) and creates the first profile. Then scan, check the plan and queue.

## Features

- **Strip unwanted tracks** - remove audio (commentary, foreign dubs) and subtitles (SDH, foreign) without re-encoding, so quality is untouched. A typical 4GB file processes in about a minute depending on disk speed. Cutting spare audio tracks alone often saves 10-30%.
- **Original language detection** - integrates with your *arr stack so foreign films and shows always keep the correct audio track
- **Automatic processing** - webhook support to process new imports as they arrive
- **Per-directory profiles** - different language and track rules for different collections (e.g. anime vs western media)
- **Language priority & track limits** - control track ordering per language, limit tracks per language (e.g. keep only the best English audio track), and choose between best quality or smallest size
- **Fallback languages** - hang a language under another so it is only kept when the one above it is missing. "English subs, but only if the file has no German ones"
- **Regional language variants** - tells VFQ apart from VFF/Truefrench, Latino from Castilian, and more. Reads BCP 47 tags and track names, so "keep Quebec French, drop the France dub" just works
- **Smart metadata fixes** - cleans up encoder tags and codec dumps from track names. Uses mkvpropedit for metadata-only changes (instant, no remux needed)
- **Safe by default** - validates the output file before replacing the original. If anything fails, the original is untouched.
- **Library overview** - full breakdown of codecs, resolutions, and languages across your library
- **Library categories** - filter the Library page by the folder right under each profile directory (`/movies/anime/...`, `/tv/live-action/...`), with file counts; only folders that exist are listed. Link to it with `/library?category=anime`


Supports Matroska (`.mkv`, `.webm`) and MP4-family (`.mp4`, `.m4v`).

### SDR only at 2160p

`{range}` in the video track name writes "SDR" only for 4K video (2160p and up). Below 4K every file is
SDR, so nothing is written, the same rule as tag_release, Radarr's SDR custom format and Ripparr.

### Disc country in the file name

Remuxarr never renames a file itself: after each conversion it asks Sonarr or Radarr to rescan the
file and rename it, so the name follows their naming format. The `[GBR]` in a name comes from the
rename-only country custom formats (homelab `create_rename_cfs.py`), and those read the release name
the arr stored at import and the current file name, never the MKV's tags. So when the file has a
`DISC_COUNTRY` tag (GBR, DEU, USA..., UK and GER are read as GBR and DEU) and the arr doesn't show that
country's format yet, Remuxarr first writes the country into the arr's release name for the file,
as a scene name ending in `-NAMEFIX` like `fix_file_info.py` does, then asks for the rename. The
conversion log says what it wrote, or why the name gets no country (the arr refused the name, has no
such custom format, or still reads another country from the current file name).

### Track descriptions

`{description}` in a track name template is the text that isn't from the template: the current name
minus the part one of the profile's templates wrote (default or flag override), so a rerun never
nests a name inside itself. The custom conversion has a Description box under each audio and
subtitle name, the same as Ripparr's disc page:

- What you type fills `{description}`, and the name below updates to what will be written.
- A template without `{description}` puts the text in brackets at the end, and keeps it on later runs.
- Text starting with `=` is the whole name, as typed.
- A commentary with nothing typed gets "Commentary", unless its template already says it
  (`{language} (Commentary) - {description} - {codec}`).
- Text from a name that only repeats what the rest of the name says is left out, in `{description}`,
  `{trackname}` and `{originalname}`. Release groups often name a commentary subtitle
  "English (Commentary)"; under the template above it becomes "English (Commentary) - PGS", not
  "English (Commentary) - English (Commentary) - PGS". The language's other names and codes (ENG,
  Français) count as said, and so do words that mean the same flag (Commentary/Commentaire,
  SDH/CC/HI, Forced/Foreign/Signs) and "Subtitles". "Commentary with the director" is kept. The
  word lists live in `RedundantName.cs`; a setting to add your own is planned for v2.
- A number on such a flag stays, once: "English (Commentary #2)" under that template becomes
  "English (Commentary #2) - PGS", so several commentaries stay apart.
- A name no template wrote that is the language and a note in brackets, like "English (Trivia)",
  keeps the note in brackets at the end under a template without `{description}`:
  "English - PGS (Trivia)". Other names ("Surround 5.1") are still dropped.

### Tracks, chapters and tags on the file page

A file's page opens with its **Tracks** table: the custom conversion, inline and already filled with
what the selected profile would write. Tracks it keeps are ticked, in its order (language priority or
custom rules), with its names, languages and flags; the ones it drops are unticked under their own
type. Each row shows the codec, resolution and HDR or channels and Atmos, and the length, and
**Now:** under a track says how the file has it today when the profile changes it.

Tick or untick tracks, move them with the arrows, and change languages, names, descriptions and flags.
Below the tracks, always open:

- **Chapters**: every chapter with its number, start time and title (and the original title when the
  track name backup has one). **Keep the chapters** follows the profile's "Remove chapters"; turn it off
  to remove them all. Titles can be typed (MKV only), numbered "Chapter 1, 2, 3..." or put back from
  the backup; **Now:** under a changed title says what the file has.
- **Global tags**: the usual tags (the ones tag_release.py and Ripparr write: TMDB, IMDB, TVDB2,
  RELEASE_NAME, RELEASE_GROUP, SOURCE_RELEASE_GROUP, DISC_TITLE, DISC_COUNTRY, SOURCE, VIDEO_CODEC,
  HDR_FORMAT, DV_PROFILE, EDITION, LABEL, ORIGINAL_LANGUAGE, ABSOLUTE_EPISODE, QUALITY, IMPORTED,
  RIPPED_WITH) are always listed, empty when the file doesn't have them; an empty one is not written.
  The file's other tags follow, and **Add tag** adds any other. MKV only.
- **Tags that follow the file** (1.12.0): every conversion, profile run or custom, also brings
  `DV_PROFILE` ("7 FEL", "7 MEL", "8", "5"), `HDR_FORMAT` ("DV HDR10", "HDR10+"...) and `VIDEO_CODEC`
  in line with the video track it writes, spelled as tag_release.py and Ripparr write them, and puts the
  `EDITION` tag's edition in a "Movie Name (YYYY) - Edition" title. A tag that already says the same
  is left alone ("8.1" is profile 8, a scan without dovi_tool keeps "7 FEL", HDR10+ is not taken back
  to HDR10, PQ counts as HDR10). Dolby Vision gone takes `DV_PROFILE` with it, SDR takes `HDR_FORMAT`.
  A file with none of the usual tags gets nothing added. The box under the file title lists what will
  change before anything is queued, each tag's row says it too, and the conversion log has a "Tag
  update" line for each. A tag or title typed by hand keeps the typed value. The title is also
  checked (empty, a release name, no year, no SxxEyy, an edition without an `EDITION` tag), as a
  warning only: Radarr and Sonarr write it on the next Rename. IDs, `SOURCE` and `EDITION` never change.
- **Tags Before / Tags After** (1.12.1): a conversion's details page shows the file's global tags under
  the tracks, before and after, like the tracks: each tag the conversion added, changed (with "was ...")
  or removed is marked, and Tags After counts them. Any tag change shows, not only the ones above.
- **Metadata issues, spelled out** (1.12.2): a file the dashboard counts under Metadata issues says why at the
  top of its page: each thing its profile would still change, with the rule behind it ("Track 1 (English
  TrueHD): Original flag off -> on (audio in the film's original language (English) gets it)", a name the
  template would rewrite, a language code, the audio or subtitle order). Those tracks are highlighted in the
  table with the same line. When the count comes from an older scan and nothing would change now, the box says
  so: Analyze File scans the file again. "Now:" under a track also shows the Original flag.
- **Original flag from the table** (1.12.4): filling the table from a profile now takes the profile's
  Original flag too (audio in the film's original language gets it, other audio loses it), and changing an
  audio track's language moves the flag with it. Before, a run from an edited table wrote the file's old flag
  back, so a remuxed file stayed under Metadata issues. Matroska audio rows have an **Original** toggle
  (circle-check) next to AD. Rows with an issue get an amber edge and a faint tint instead of a yellow fill.
- **Canadian and Parisian** (1.12.5): "Parisian" (and "Parisien", or "France" on a French track) in a
  name marks the track French (France), as "Canadian" already marks French (Canada), so the file gets the
  fr-FR or fr-CA language tag. A variant's own words count as its language in a name: "French (Canadian)
  (Commentary #1)" on a French (Canada) track becomes "French (Canada) (Commentary #1) - PGS" instead of
  keeping "French (Canadian)" after the template's language, and a name an earlier run nested comes apart.
- **English (US), (UK), (Canada), (Australia)** (1.12.6): from the track name only ("English (British)",
  "American English", "Canadian" on an English track). They have no language tag of their own: the file keeps
  `eng`, and an `en-US` or `en-GB` tag still reads as plain English, because many WEB releases tag every
  English track en-US. Pick one in the custom conversion and the name carries it, as on MP4.
- **Region hint on the subtitle check** (1.12.7): Check (or the whole-track check) on a French or English
  subtitle track also reads its words. Québec words ("fin de semaine", "courriel") or France words
  ("week-end", "parking"), US spelling ("color", "center", "mom") or British spelling ("colour", "centre",
  "mum") show under the track with the words found and a **Set French (Canada)** / **Set English (UK)**
  button. A hint only: nothing is set until you click. Canadian English subtitles mostly spell the British
  way. The word lists live in arrkit (SubtitleRegion), shared with Ripparr.
- **Original names after a second remux** (1.12.8): the saved original names now pair up by language
  first. A track the first remux tagged fr-CA or fr-FR finds its "French (Canadian)" or "French (Parisian)"
  original instead of the Czech or Danish track that came before it in the source. A track whose language
  you changed by hand only gets a name when one original of its kind is left; otherwise it shows none.
- **Special tracks** (1.13.0): MKV has no flag for an isolated score, a music and effects mix, a sing-along,
  karaoke, lyrics, trivia or pop-up track, so only the name says what it is. A track whose name (or the name it
  arrived with) has one of these words keeps it through the naming templates: as `{description}` when the
  template has it, else in brackets right after the language, the way the overrides write "(SDH)":
  "English (Sing-Along) - PGS", "French (Canada) (Sing-Along) - PGS" (1.13.2; 1.13.0 put it at the end, and
  the next run moves it). It is kept on top of a language's track limit, never becomes
  the default track, doesn't count as its language being there, sorts with the commentary, and is left out of
  the SDH check, the "Commentary or AD?" hint and the "few captions" hint. The word list is in
  **Settings > Processing > Special tracks**, one kind per line, label first; the defaults live in arrkit
  (SpecialTracks).
- **Remux a file reaches the library** (1.19.1): the page lists the library's top folders (/movies, /tv,
  from the profiles' folders) next to the folders outside the library, so a plain folder such as
  /movies/TO-CHECK can be picked. The result still goes to the clean folder.
- **Tracks stay in the file's order** (1.19.0): the Tracks table on the file page lists the tracks as the
  file has them today (as VLC or MKVToolNix shows them), so a track is easy to check in an outside player.
  A New # column gives each kept track's number after the remux (an arrow when it changes, "-" when
  dropped); flags, languages and the arrows change New #, never the rows.
- **SDH commentaries** (1.18.0): a subtitle track flagged both SDH and Commentary (a transcript of the
  commentary with sound labels) is a commentary first. It takes the Commentary name override with "(SDH)"
  after the language, "English (SDH) (Commentary) - PGS" ("English (SDH) (Commentary #1) - PGS" when
  numbered); without a Commentary override, the SDH one with "(Commentary)" after its "(SDH)". It used to
  take the SDH override and lose "Commentary". "Remove SDH" leaves it alone; "Remove commentary" decides.
- **Track sizes** (1.17.0): the Tracks table shows each track's size and its share of the streams under
  its format, read from the statistics tags mkvmerge and MakeMKV write (NUMBER_OF_BYTES), so nothing reads
  the file. Under the table, the unticked tracks' total. When the tags no longer add up to the file's size
  (a file rewritten by ffmpeg keeps the old tags), sizes show with "~" and a warning icon; the tooltip says
  who wrote the tags and when. A file without the tags shows no size.
- **Keep special tracks** (1.16.0): a switch in the profile's Audio and Subtitles sections keeps every
  special track (a name with a word from Settings > Processing > Special tracks: isolated score, music and
  effects, sing-along, trivia...) and every track in *No linguistic content* (zxx, how discs tag an
  isolated score, even unnamed), whatever the allowed languages, excluded codecs and "Remove commentary"
  say. Off by default; special tracks were already kept past a language's track limit.
- **Readable order warning, track numbers, Special kind** (1.15.0): the audio or subtitle order warning
  names the tracks that move and where to, instead of a list of numbers; each row of the Tracks table
  shows its track number; special tracks (sing-along, trivia) are their own kind in *Order within a
  language*, so they can go before SDH.
- **Read every caption, whole-track SDH check in profiles** (1.14.0): after a whole-track check, **Read every
  caption** lists the whole track with the SDH, commentary and region lines marked (see Track checks), as
  Ripparr's whole-film subtitle preview does. The profile's "Add an SRT without SDH" gets **Check the whole
  track for SDH, not a sample** (see SRT without SDH).
- **Region check always says what it read** (1.13.1): when the words are unclear, the line under a French or
  English track still shows what was found ("Québec words: none. France words: mec. A space before ? and ! in
  143 of 150."). French tracks also go by their punctuation when the words say nothing: France puts a space
  before ? and ! ("Quoi ?"), Québec usually doesn't ("Quoi?"). It takes 20 of them and an 85% share; the
  Québec side is the weaker clue, as OCR can miss a narrow space.

The file title is at the top. There is one queue button, **Add to Queue** at the top of the page. Once
anything in the table is changed (a track ticked or unticked, moved, renamed, a language or a flag, the
title, chapters or tags), it converts exactly what is shown, and "With your changes to the tracks below"
shows next to it. While nothing is changed, it runs the profile as it is, worked out again when the file's
turn comes. Picking another profile at the top, or **Back to the profile**, fills everything again (the
profile's "Remove chapters" and "Clear the file title" included).
The Remux a file page uses the same table.

The table keeps the profile's order and default flags while you edit it, so one conversion writes what
the next profile run would: ticking SDH, Forced or Commentary, changing a language, or ticking a track
back in moves the track where the profile puts it (*Order within a language* included), and the default
flags follow the profile's rule with the new flags (an SDH track loses Default under *Spec compliant*).
Moving a track with the arrows makes the order yours (a note above the table says so), and setting
Default by hand makes that type's default flags yours; applying the profile again starts both over. An
unticked track stays on its row.

### Track checks

The checks, taken from Ripparr, sit in the **Check** column of the Tracks table (file page and Remux a
file), on each audio and subtitle row, next to the track's name and flags:

- **Listen** (headphones) plays 20 seconds of an audio track (from a third of the way in), as stereo AAC.
- **Preview** (card) shows up to 24 captions of a subtitle track: pictures for PGS, text for SRT and ASS.
- **Check** (magnifier) reads up to 120 captions (Tesseract OCR for PGS, in the language the row has)
  and says whether the track looks like SDH (sound descriptions, speaker labels, lyrics) or a commentary.
- **Whole track** (list with ticks) reads every caption of the track in one ffmpeg run, then runs the
  same SDH and commentary check on all of them, with the exact count ("Whole track: 1,412 captions
  (3 forced)"). A PGS track needs Tesseract on every picture, so a long film takes a few minutes; the
  row shows how far the OCR has got.
- **Read every caption** (1.14.0), under a whole-track check's result, lists every caption it read with
  its time, as text (what Tesseract read, for PGS; the image button shows the caption's picture to compare).
  Lines behind the guesses are marked: SDH text, commentary words, Québec or France words, US or British
  spelling, forced. Buttons with counts show only one kind ("Québec words (3)"), and Find text searches
  the lines, ignoring case and accents. The words come from arrkit (CaptionMarks), the same rules as the
  check.

What they find opens on a row under the track, each part with its own Close. When the check disagrees
with the row's flags, **Use these flags** sets SDH and commentary on that row. A lossy stereo track after a
multichannel one in the same language gets a **Commentary or AD?** hint under it (the file can't say
which), with Commentary and AD buttons that set the flag; the hint goes once either is set. Audio rows
have an **AD** flag button (eye) for audio description.

Pick two or more PGS tracks with **Compare** (split button) and **Side by side**, under the table, lines
their captions up by time (from the same slices), as Ripparr's compare page does: handy to tell the
forced track from the full one, or SDH from plain subtitles. The results stay when the table is filled
again from the profile.

**Empty tracks.** A subtitle track with no captions is shown as **Empty** without any check, from the
statistics tags mkvmerge and MakeMKV write (NUMBER_OF_FRAMES). A track that is not forced but has fewer
than 10 captions in a film over 20 minutes gets **Only ~N captions**, with a **Forced** button. A sample
check that finds no caption in the slices says so and suggests the whole track; the whole-track check
also catches PGS tracks that only hold blank pictures. Each of these has a **Leave it out** button that
unticks the track, so the conversion drops it.

**Check the ticked tracks.** Above Side by side, **Sample** and **Whole tracks** run the check on every
ticked subtitle track (that can be read), one after the other, with the results on each row.

Preview, Check and Compare read only 12 slices of 40 seconds, spread over the film past the titles and
before the credits, with ffmpeg, so a 60 GB remux takes seconds, not a full read. VobSub and DVB picture
subtitles are not read. The image ships Tesseract with English, French, German, Spanish and Italian.

### Release label and progress

- The release label (Criterion, Arrow...) is the `LABEL` row of the global tags, the standard Matroska
  tag ("the imprint on the disc"), as Ripparr does; Jellyfin shows it as "Release: ..." through
  edition_tags.py. Files tagged before 1.1.2 have it in `DISTRIBUTED_BY`, listed under the usual tags:
  copy it to `LABEL` and remove it.
- A running conversion shows two bars, as in Ripparr: the current step (remux, check, swap, rescan...)
  and the whole conversion.
- The sidebar's Docs link opens this file, and the version links to the repository.

### Checking the new file

Before the new file replaces the original, Remuxarr also checks (from Ripparr's verify step):

- chapters the plan keeps are still there (a failure: the original stays);
- in MKV files, each track's name, language and default/forced/SDH/AD/commentary flags as planned (a
  warning in the conversion log: the file plays, a player only shows or picks something else).

### SRT without SDH

The profile's Subtitles section has **Add an SRT without SDH when a language only has SDH subtitles**
(off by default, MKV only), as Ripparr has. When every full subtitle track (not forced, not commentary)
the profile keeps in a language is SDH and one of them is PGS, the conversion:

0. counts a track as SDH when the file flags it, its name says so, or the conversion sets the flag (an SDH
   flag ticked in the file page's Tracks table gives the SRT in that same conversion). A PGS track with no
   SDH flag in a language that has no plain text track is checked first, as Ripparr does: Tesseract reads
   120 captions from slices spread over the film, and a track with SDH text in a tenth of them is flagged
   SDH in the output and treated as such (discs often leave the flag off, French "SME" tracks especially).
   **Check the whole track for SDH, not a sample** (under the setting, 1.14.0) reads every caption of
   that track instead: minutes per track instead of seconds, surer on a track with only a few sound labels;

1. extracts that PGS track with mkvextract and reads every caption with Tesseract;
2. takes the SDH text out ([door slams], JOHN:, ♪) and drops captions that were nothing else;
3. muxes the SRT in with the remux, named and placed by running the profile on the file as if the SRT
   were already there, so the next scan leaves it alone. If the profile would drop an SRT, none is made.

A track that gives no SRT (Tesseract missing, no text) is logged and the file is converted as if the
setting were off. A custom conversion adds one too, from the flags it sets, but is never sampled: its
flags are the ones chosen in the table. Reading a film takes a few minutes; files already in the library
get it the next time they are queued.

### Order within a language

With the subtitle **Track order** set to *Alphabetical* or *Match language priority*, the profile's
Subtitles section has **Order within a language**, as Ripparr has (off by default: the file's own order).
Within each language the subtitle tracks then come by kind in the profile's order (Forced, Full, SDH,
Special, Commentary by default, moved with the arrows), then text or pictures first (**Text (SRT) before pictures
(PGS)**, off by default), then as in the file. A track is Commentary if flagged so, else Forced, else SDH,
else Full, so the SRT made without the SDH text is a Full track and goes before the SDH picture track it
was read from. A sing-along, trivia or other special track (Settings > Processing > Special tracks) is
Special (1.15.0; before, it sorted with the commentaries); an order saved before 1.15.0 gets Special right
before Commentary. When a file is out of order, the line above the subtitles says which tracks move, by
number and name ("#9 "English (SDH) - PGS" moves from 5th to 2nd"): the table already shows the new
order, and each row shows its number in the file today (#9). After turning it on, the next scan marks library files whose subtitles are out of that
order as needing work (*Needs Metadata Fix*), and converting them reorders the tracks (a remux).

### Copy subtitles

**Copy subtitles** in the menu adds subtitle tracks from other files to a movie or to the episodes of
a series, for a language the library copy lacks. The donors are files outside the library: another BD remux of the
same show, or loose `.srt`, `.ass`, `.ssa` and `.sup` files. They are read from the folders listed in
Settings > Processing > **Folders outside the library** (default `/downloads` and `/mnt/pc`, which
have to be mounted in the container; read-only is enough).

1. Pick a series or a movie in the library (a folder with S01E02-style names is a series; the
   All / Series / Movies buttons filter the list) and a donor folder (its sub-folders are read too).
2. Episodes are matched by name: `S01E02` (also `S01E02E03` and `S01E02-E03`), `1x02`, or an anime's
   absolute number (`Show - 012`). A movie takes the donors whose name, or folder name, starts with
   its title and has its year (`Corpse.Bride.2005.1080p.BluRay.REMUX-GRP.mkv`, `Corpse Bride 2005.fr.srt`).
   A row without a match gets a dropdown to pick a donor by hand, and any row can take another donor
   or lose one.
3. Tick the kinds of track to copy for the whole batch (language, forced, SDH, commentary, picture or
   text). Languages the series has no full subtitles in start ticked. A loose file's language and flags
   come from its name (`Show S01E02.fr.forced.srt`, `.en.sdh.srt`, `.French.srt`); they can be changed.
4. **Check timing** finds, per donor, the stretch and the shift:
   - the stretch comes from the two lengths: within 0.5 % is none (a different logo is a shift);
     about 4 % is PAL 25 fps against 23.976 or 24 fps. Loose files have no length, so all three are tried;
   - the shift lines up the caption start times of a subtitle track both files have (the same language
     when there is one, read in eight 90 s windows with ffprobe), else the chapters;
   - the badge says how many captions line up. "Weak" is normal when two languages are compared.
     The shift and stretch can be set by hand, and the eye button shows a minute of captions of the file
     and the donor side by side, the donor's at the time they will play.
   - **Auto-sync** is for a release cut differently (an ad break, a longer or shorter scene), where no
     single shift fits: [alass](https://github.com/kaegi/alass) retimes each ticked *text* track part by
     part. It lines the donor up with a subtitle track of the file (only its caption times are read, so
     PGS works as the reference too, and the language does not have to match), or with the file's sound
     ("with the file's sound", also used when the file has no subtitles; slower and less sure). With
     subtitles, alass runs with and without its frame-rate guess and the copy whose captions meet the
     file's best is kept; the badge says how many line up. The note lists the parts it moved
     ("3 parts moved apart: +2.5 s (13 min), -4.0 s (13 min), +1.2 s (9 min)"), the side by side shows the
     retimed copy, and Undo goes back to the shift. The retimed copy (UTF-8, ASS kept as ASS) waits in
     `/config/subtitle-sync` and is what the queue copies in, with the track's language, flags and name;
     copies older than 30 days are deleted when the page opens. Picture subtitles (PGS, VobSub) cannot be
     cut up: they keep the shift and stretch, also when the same donor's text tracks are auto-synced.
5. The last column is the dry run: the tracks each file gets, named and flagged by its profile as if it
   already had them. **Queue** adds one normal conversion per episode. Right before it runs, the
   donors are probed again and the profile runs again with them; mkvmerge reads each donor track as its
   own input (`--sync` for the timing, `--sub-charset windows-1252` for an SRT that is not UTF-8), and
   the usual output checks run before the original is replaced.

MKV files only. Conversions queued from this page show what was added in their log.

### Remux a file

**Remux a file** in the menu remuxes any video file outside the library: a download in `/downloads`,
a file on a USB disk in `/mnt/pc`. The source is only read; the result is written to the clean folder,
`/downloads/import/clean` by default, under the same file name. Import it from there.

1. Browse the folders outside the library (the same list as Copy subtitles; in `/mnt/pc` only the
   disks that are plugged in show) and click a video file. Its tracks are read and shown.
2. Pick a profile, and the original language: Radarr and Sonarr give it for library files, here it is
   guessed from the default audio track and can be changed. The tracks table previews the profile.
3. **Remux with** the profile. Change the **Tracks** table first (filled from the profile, as on a
   library file's page: keep, rename, reorder and flag tracks, chapters and tags) and the same button
   writes the table as shown.

The conversion goes through the normal queue and its checks (no lost tracks, HDR or length). It always
remuxes, even when the profile would change nothing, so there is always a clean copy. A file of the
same name already in the clean folder is never overwritten: the page says so and the queue refuses.
Radarr and Sonarr are not told and no post-processing runs. The file only has a library row while its
conversion is queued or running. The **Recent** list on the page links to each conversion.

Settings > Processing > **Remux a file: clean folder** sets the folder. It has to be mounted
read-write, the only folder outside the library Remuxarr writes to:

```yaml
    volumes:
      - /downloads:/downloads:ro
      - /downloads/import/clean:/downloads/import/clean   # Remux a file writes here
      - /mnt/pc:/mnt/pc:ro,rslave
```

The host folder has to exist before the container starts. Settings > Status lists it with its free space.

## Configuration

| Variable | Description | Default |
|---|---|---|
| `TZ` | Timezone | `UTC` |
| `PUID` | User ID for file permissions | `888` |
| `PGID` | Group ID for file permissions | `888` |
| `UMASK` | Permission mask for files Remuxarr writes, e.g. `002` for group-writable libraries | `022` |
| `REMUXARR__AUTH__RESET` | `true` removes the login on the next start, if the password is lost. Remove it again afterwards | unset |
| `Logs__KeepLines` | How many log lines the Logs page's "Last N lines" tab keeps across restarts (100 to 100000), in `/config/logs/remuxarr.jsonl` | `2000` |
| `Remuxarr__Updates__Enabled` | `false` turns off the daily look for newer tool versions (Tools page) | `true` |

| Path | Description |
|---|---|
| `/config` | Database and settings |
| your media folders | Any mount path works; use the same paths as Sonarr and Radarr so webhooks need no mapping |

### Settings

Each Settings tab has its own address (`/settings/processing`, `/settings/status`...), as in the sister apps, so a
tab can be bookmarked. **Status** shows the folders Remuxarr uses with their free space (a folder that is not mounted
shows as missing), the mkvmerge / ffmpeg / dovi_tool / database checks, the integrations and what is in the database.

### Logs

The Logs page is the one every sister app has (arrkit's LogView): **Since start** and **Last N lines**,
exact level filters and a search. Lines are kept in memory and in `/config/logs/remuxarr.jsonl`; `docker logs`
still has everything. A conversion's own log stays on its page under Conversions. The old database log table
is dropped on the first start of this version.

### API

The API is authenticated with the `X-Api-Key` header (Settings > API). `GET /api/stats` gives library
statistics for [Homepage](https://gethomepage.dev/widgets/services/customapi/), `POST /api/queue` queues
every file that needs work and `GET /api/conversions` lists conversions so a script can follow them.

## Shared code: arrkit

The subtitle code behind Track checks (PGS reader, OCR, SDH cleaner, classifier, track sampler) is
shared with Ripparr in [arrkit](https://github.com/yannb2/arrkit), a git submodule in `arrkit/`.
Clone with `--recurse-submodules`, or run `git submodule update --init` in an existing clone:

```sh
git clone --recurse-submodules https://github.com/yannb2/remuxarr
git -C arrkit pull origin main && git add arrkit   # newer arrkit, then commit
```

Its tests live in arrkit, not here.

## Tools and updates

The image pins FFmpeg (BtbN static build), MKVToolNix, dovi_tool and alass (built from crates.io) with the `ARG` lines in
`Muxarr.Web/Dockerfile`; the `env` block of `build-and-deploy.yml` repeats them for the tests and
the image build args (a test checks they match). The **Tools** page (sidebar) shows what each
tool reports, the pin and the newest upstream version, looked up once a day
(`Remuxarr__Updates__Enabled=false` turns that off); Remuxarr never installs anything.
Every Monday the "Tool updates" workflow opens a pull request bumping both files when something
newer is out. It needs Settings > Actions > General > "Allow GitHub Actions to create and approve
pull requests".

## Building and testing

```sh
git clone --recurse-submodules https://github.com/yannb2/remuxarr
dotnet build Muxarr.slnx
dotnet test Muxarr.Tests
```

The tests need `mkvmerge`, `mkvpropedit`, `ffmpeg` and `ffprobe` on the `PATH` (CI installs the pinned
versions). New EF Core migrations go after the latest one in `Muxarr.Data/Migrations`.

## Licence

GPL-3.0, see [LICENSE](LICENSE.md). Based on [Muxarr](https://github.com/KirovAir/muxarr) by KirovAir.
Remuxarr is not affiliated with Muxarr, Sonarr, Radarr or any other *arr project.
