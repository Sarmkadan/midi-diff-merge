# midi-diff-merge

Semantic diff and three-way merge for Standard MIDI Files (`.mid`), so composers and game-audio teams can keep
MIDI in git with readable diffs and merges that do not corrupt the file.

## What

- `mididiff a.mid b.mid` shows what changed musically: notes, CC, program changes, tempo and time signature,
  with `bar:beat` positions instead of byte offsets.
- `midimerge base ours theirs -o out.mid` merges two edits of the same file at note level. Edits to different notes
  combine cleanly; the same note edited differently on both sides becomes a conflict region.
- `mididiff git-install` registers both as a git textconv diff driver and merge driver.

## Why

Git treats `.mid` as binary: `git diff` says "Binary files differ" and a merge forces you to throw away one side.
A MIDI file is really a set of timed events, so it can be diffed and merged like text, as long as the tool
understands running status, note on/off pairing and tempo maps.

## Install

Requires the .NET 10 SDK.

```sh
git clone <this repository> && cd midi-diff-merge
dotnet pack src/MidiDiffMerge.Cli -c Release -o ./nupkg
dotnet tool install --tool-path ./tools --add-source ./nupkg MidiDiffMerge.Cli
export PATH="$PWD/tools:$PATH"
```

Or run it directly with `dotnet run --project src/MidiDiffMerge.Cli -- a.mid b.mid`.

`midimerge` is the same binary invoked under that name (a symlink or copy works); `mididiff merge ...` is equivalent.

## Quick start

```text
$ mididiff old.mid new.mid
--- old.mid
+++ new.mid
@@ (tempo map) @@
~ 1:1        tempo 120 bpm (500000 us/qn) | value 500000 -> 461538
@@ Piano @@
- 3:2        note D4 vel 96 len 1 beat (480t) ch1
+ 3:2        note E4 vel 96 len 1 beat (480t) ch1
~ 4:1        note C4 vel 80 len 2 beats (960t) ch1 | vel 80 -> 104
```

Options shared by diff and merge:

| Option | Meaning |
| --- | --- |
| `--json` | JSON output for tooling (diff only) |
| `--quantize 1/16` or `--quantize 120` | snap onsets and lengths to a grid before comparing |
| `--positions bars` or `--positions seconds` | print positions as bar:beat (default) or seconds from the start of the file |
| `--onset-tolerance <ticks>` | onsets this close still count as the same note |
| `--duration-tolerance <ticks>` | length difference that is not reported |
| `--velocity-tolerance <n>` | velocity difference that is not reported |

Exit codes: diff `0` identical, `1` different; merge `0` clean, `1` conflicts; `2` usage or file error.
On conflicts the merged file keeps the "ours" side and a report is written to `out.mid.conflicts.txt`
(or stderr with `--report -`).

### Git integration

```sh
cd my-game-audio-repo
mididiff git-install          # local repo config + .gitattributes
mididiff git-install --global # global config; prints the .gitattributes lines to add
```

This sets `diff.midi.textconv = mididiff textconv` and `merge.midi.driver = mididiff merge %O %A %B -o %A --report -`
and maps `*.mid` / `*.midi` to them.

## How it works

1. `SmfReader` / `SmfWriter` parse and write SMF type 0/1 (running status, meta and sysex events).
2. `SongModel` turns each track into `MidiItem`s (notes paired by `NoteModel`, CC, program changes) and collects
   tempo and time signature events into a tempo map. Everything else is kept verbatim.
3. `TrackAligner` pairs tracks by name, then channel. `ItemAligner` aligns items with an LCS on
   (kind, channel, key, onset) and `MidiDiff` classifies them as added, removed or changed.
4. `ThreeWayMerger` aligns base with each side and applies both change sets, producing `ConflictRegion`s
   where they collide.

## Library use

```csharp
var diff = MidiDiff.Compare(SongModel.Load("a.mid"), SongModel.Load("b.mid"), new DiffOptions { Quantize = 120 });
Console.Write(ReportFormatter.FormatText(diff));
```

## Roadmap

- v0.1 (this release): notes, CC, program changes, tempo, time signature, tolerances, git drivers.
- v0.2: pitch bend, aftertouch and sysex as diffable items; conflict markers as marker meta events in the output;
  track rename detection by content similarity; Myers diff for large tracks; SMPTE division positions.
- Later: per-track merge strategies, HTML piano-roll diff view.

Out of scope: MIDI 2.0/UMP, real-time device I/O, notation rendering and DAW project formats.

## License

MIT - see [LICENSE](LICENSE).
