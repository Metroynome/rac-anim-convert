# rac-anim-convert

Convert Ratchet hero animations between RAC1, RAC2, UYA and Deadlocked.
[Start with hero-convert](#ratchet-hero-conversion-across-rac1-through-rac4)
or [download a standalone build](https://github.com/Metroynome/rac-anim-convert/releases).

**Testing is limited to the Ratchet hero moby.** Other mobys are cataloged
for reference. Only selected animations have been previewed in PCSX2.
The Novalis hip-sway preview used ten sampled keys. The full 61-key
Deadlocked-to-RAC1 preview caused a TLB miss. Keep backups and check
sequence capacity before loading converted files into a game.

Build with the .NET 10 SDK. Run from this directory.

```powershell
dotnet build
dotnet run -- detect ../../Horizon/wrench/games/uya_scus_973_53/levels/singleplayer/10_zeldrin_starport/ratchet_seqs/0.bin
dotnet run -- convert examples/source.json examples/target.json result.json
```

## Windows, Linux and macOS

Use `dotnet build` and `dotnet run` on any of the three platforms with the .NET 10 SDK.
To publish standalone executables for all four targets from one machine, run

```sh
dotnet msbuild -t:PublishAll
```

Find each executable under `bin/Release/net10.0/<runtime>/publish/`.
The runtime folders are `win-x64`, `linux-x64` (glibc), `osx-x64` (Intel)
and `osx-arm64` (Apple silicon). These builds include .NET. The first publish
may download runtime packs from NuGet.

For another architecture, such as ARM64 Linux, run
`dotnet publish -c Release -r linux-arm64 --self-contained true -p:PublishSingleFile=true`.

On Linux or macOS, run the following from the publish folder. The first command
restores execute permission if it was lost during transfer from Windows.

```sh
chmod +x rac-anim-convert
./rac-anim-convert --help
```

The build does not sign or notarize macOS distributions for Gatekeeper.

## Bone counts for all six games

The [bone catalogs](catalog/README.md) are embedded in the executable.
Search by case-insensitive name fragment or exact ID. Output is tab-separated.

```sh
dotnet run -- bones rac3 Ratchet
dotnet run -- bones rac4 0x251c
dotnet run -- bones all Nefarious
```

## Source identification

| Category | Title | Evidence |
| --- | --- | --- |
| rac1 | Ratchet & Clank | Wrench rac |
| rac2 | Going Commando | Wrench gc |
| rac3 | Up Your Arsenal | Wrench uya |
| rac4 | Deadlocked | Wrench dl |
| rac5 | Size Matters | Raw ANIM v15 clip and track tables |
| rac6 | Secret Agent Clank | Individual APE ANIM chunk and track allocations |

The nearest ancestor gameinfo.txt takes priority. It identifies the Wrench extraction for any file, even a foreign file copied there. Keep original paths for RAC1–4. Detached sequences without identifying metadata may return unknown. Outside Wrench, JSON uses rig.game and native probes are heuristic. Supply individual animation payloads, not archives. Exit codes are 0 for success, 1 for unknown and 2 for errors.

Forge's PackerHelper.cs copies animations between compatible moby folders. That operation does not establish joint correspondence. Keep a separate target profile per character and variant, including SP and MP.

## Inspect and extract native RAC3 and RAC4 sequences

From this directory in the Metroynome checkout, try these examples with the sibling Horizon checkout.

```sh
dotnet run -- inspect model ../../Horizon/wrench/games/uya_scus_973_53/moby_classes/hero/0_ratchet/core.bin
dotnet run -- inspect folder ../../Horizon/wrench/games/uya_scus_973_53/levels/singleplayer/10_zeldrin_starport/ratchet_seqs
dotnet run -- extract ../../Horizon/wrench/games/dl_scus_974_65/moby_classes/enemies/3709_sheep/core.bin 2 sheep-2.bin
dotnet run -- inspect sequence sheep-2.bin rac4
```

Supply `rac3` or `rac4` as the last argument for detached files. This overrides Wrench metadata.
Inspection writes JSON to stdout. Model slots are zero-based and may be empty.
Ratchet's UYA campaign model has 111 joints and 127 slots. The separate files in
`ratchet_seqs` supply the animations. Folder inspection reads numbered .bin files
in numeric order, keeping gaps. A single standalone file uses slot 0.

Extraction writes a new standalone binary for an embedded sequence. It rebases
ordinary UYA frame pointers and preserves DL relative offsets. It skips no bytes
inside the reported range. Trailing alignment padding may be omitted.
UYA auxiliary offsets and packed UYA extraction are unsupported. For packed UYA
inspection the length is the available container span. Only the frame table
and pointer bounds are checked, so a damaged packed payload can pass inspection.

The layouts follow Horizon's DL.Level MobyClass, MobySeqUYA and MobySeqDL readers.
Native inspection and extraction preserve encoded frames. They do not produce
the JSON bone poses used below or modify the source model.

## UYA Ratchet campaign to multiplayer

The [joint map](catalog/uya-ratchet-map.txt) lists all 111 campaign joints in CSV format.
Indices start at zero. Blank multiplayer fields mean the campaign joint was omitted.
Parent -1 denotes the root. This is a reconstruction from retail data. It does
not establish which authoring tools Insomniac used.

| Campaign | Multiplayer |
|---|---|
| 0–10 | 0–10 |
| 18 | 11 |
| 21–24 | 12–15 |
| 29–30 | 16–17 |
| 32 | 18 |
| 41–46 | 19–24 |
| 49–50 | 25–26 |
| 52–110 | 27–85 |

Each multiplayer joint has exactly one campaign match by the first 12 bytes
of its common translation record. Every surviving parent matches after remapping.
All 85 non-root bind matrices match through byte 59, before the parent link.
The root has a small difference at byte 44. The converter checks its orientation
and common translation separately. No removed bone lies between retained joints.

Run from this directory in PowerShell with the Wrench NTSC-U extraction available.
The commands also work on Linux and macOS with equivalent paths.

```powershell
$game = "../../Horizon/wrench/games/uya_scus_973_53"
$sp = "$game/moby_classes/hero/0_ratchet/core.bin"
$mp = "$game/moby_classes/unsorted/5916/core.bin"
$clip = "$game/levels/singleplayer/10_zeldrin_starport/ratchet_seqs/113.bin"
dotnet run -- uya-map $sp $mp
dotnet run -- uya-check $sp $mp "$game/levels/singleplayer"
dotnet run -- uya-convert $sp $mp $clip converted-113.bin
dotnet run -- inspect sequence converted-113.bin rac3
dotnet run -- uya-preview $sp $mp $clip preview-core.bin
```

`uya-convert` emits a standalone expanded sequence with file-relative frame
offsets. It reads the base XYZ rotations, signed byte and packed 10-bit deltas,
absolute components and W signs. It reconstructs W, filters sparse scale and
translation records, remaps joint IDs and writes aligned frame payloads.
The sequence retains campaign timing and trigger records. Verify event semantics
before using it in gameplay. Frame offsets need relocation when embedding the file.

`uya-preview` creates a separate multiplayer model with the poses in idle slot 0.
It requires the same key count and sufficient space in each original frame.
It preserves the multiplayer timing, frame pointers, bounds and events.
Neither command writes to an emulator, modifies inputs or overwrites existing files.
For a local RAM preview, reloading the level restores the stock model.

`uya-check` converts in memory and checks frame alignment, lengths, rotation norms
and sparse joint indices. Each of NTSC-U, PAL and NTSC-J passed 2,655 clip
occurrences across 34 campaign folders. These include repeated assets.
The test does not evaluate visible poses, weapon layers, contacts or clipping.

## JSON retargeting

The synthetic example drops the twist joint. Its 90-degree turn appears on the wrist at time 1. Root displacement halves. Output must be a new file.

- Define bones in parent-first order with one root at index 0 (parent -1). Names are unique per rig.
- rest and frame rotations are absolute local XYZW quaternions in bone order. Both rigs must share model axes and handedness.
- Frames use increasing times and XYZ root displacement. rootScale defaults to 1.
- map keys are target names and values are source names. Map root to root. Unmapped target bones retain local rest rotation. Mapped bones receive the source model-space rotation change relative to rest, converted to the target parent's space.

The general JSON path handles rotations and root displacement. It does not handle per-joint translations, scale or hand and foot placement constraints. The UYA native conversion above is specific to Ratchet.

## Deadlocked to UYA

See [the squat conversion and four-skeleton comparison](DeadlockedSquat.md) for the experimental dl-squat, dl-sway and dl-flail commands.

## Going Commando campaign to UYA multiplayer

Going Commando and UYA use the same 111 Ratchet campaign joint translations
and parent links. The [UYA map](catalog/uya-ratchet-map.txt) applies to both.
In the US v2.00 comparison, rotation entries for campaign joints 100–103
differ by about 1e-14. The converter allows absolute differences up to 1e-12
in rotation entries only. The translation records still match exactly.

```powershell
$games = "../../Horizon/wrench/games"
$gc = "$games/gc_scus_972_68_v200"
$hero = "$gc/moby_classes/hero/0_ratchet/core.bin"
$target = "$games/uya_scus_973_53/moby_classes/unsorted/5916/core.bin"
$clip = "$gc/levels/10_hrugis_cloud/ratchet_seqs/124.bin"
dotnet run -- uya-convert $hero $target $clip gc124.bin
dotnet run -- inspect sequence gc124.bin rac3
dotnet run -- uya-check $hero $target "$gc/levels"
```

Slot 124 (0x7c) is a 34-key airborne turn with a displaced landing.
This is a motion description. The original game action is unconfirmed.
The Bakisi Isles RAM test played all 34 keys at two ticks each. Its
end pose differs from its start. The CLI writes a standalone clip only.

The PAL, Japanese and both US Wrench extractions each passed 3,362 clip
occurrences across 27 level folders (74,765 keys per build). These checks
cover binary layout and rotations. Repeated level assets count multiple times.

## RAC1 Ratchet to UYA campaign and Local Play

Use expanded Wrench Ratchet clips from the original game. The campaign
encoder checks the 111-joint source and target skeletons, then writes a
standalone UYA packed clip. Pass that output to the existing multiplayer
converter for the 86-joint version.

```powershell
$games = "../../Horizon/wrench/games"
$r1 = "$games/rac_scus_971_99"
$uya = "$games/uya_scus_973_53"
$source = "$r1/moby_classes/hero/0_ratchet/core.bin"
$campaign = "$uya/moby_classes/hero/0_ratchet/core.bin"
$mp = "$uya/moby_classes/unsorted/5916/core.bin"
$clip = "$r1/levels/8_batalia/ratchet_seqs/94.bin"
dotnet run -- rac1-pack $source $campaign $clip rac1-94-sp.bin
dotnet run -- uya-convert $campaign $mp rac1-94-sp.bin rac1-94-mp.bin
```

The encoder uses absolute rotation and sparse channel values. Missing
scales default to 4096 and missing translations use rounded bind offsets.
UYA reconstructs quaternion W from XYZ and sign. Absolute channels use
more space than retail compression. RAC1 events are omitted. Check size
and frame capacity before installing either clip. The commands write new
files only and do not modify PCSX2.

The US slot 94 (0x5e) test used all 16 keys at four ticks each on Bakisi
Isles and Starship Phoenix. Its original action name is unconfirmed.

## Ratchet hero conversion across RAC1 through RAC4

Use `hero-convert <from> <source-core> <clip> <to> <target-core> <new-file> [target-reference]`.
Choose either profile in either direction. Paths below are relative to each
US Wrench game's moby_classes directory. Each core must match the known
joint count and hierarchy. RAC5 and RAC6 currently have detection only.

| Profile | Joints | Core | Source clip |
| --- | ---: | --- | --- |
| rac1 | 111 | hero/0_ratchet/core.bin | expanded ratchet_seqs file |
| rac2 | 111 | hero/0_ratchet/core.bin | packed ratchet_seqs file |
| rac3 | 111 | hero/0_ratchet/core.bin | packed campaign ratchet_seqs file |
| rac3mp | 86 | unsorted/5916/core.bin | expanded file or @slot |
| rac4 | 107 | unsorted/9207/core.bin | DL block file or @slot |
| rac4mp | 69 | unsorted/9500/core.bin | DL block file or @slot |

```powershell
$games = "../../Horizon/wrench/games"
$r1 = "$games/rac_scus_971_99"
$core = "$r1/moby_classes/hero/0_ratchet/core.bin"
$clip = "$r1/levels/8_batalia/ratchet_seqs/94.bin"
$dl = "$games/dl_scus_974_65/moby_classes/unsorted/9500/core.bin"
dotnet run -- hero-convert rac1 $core $clip rac4mp $dl batalia-dl.bin
dotnet run -- hero-convert rac4mp $dl '@90' rac1 $core flail-r1.bin $clip
dotnet run -- hero-check rac1 $core $r1 rac4mp $dl
dotnet run -- hero-check rac4mp $dl '@all' rac1 $core
```

The optional reference supplies the first pose for joints absent from the
source. Otherwise these joints use the bind pose, except that DL to rac3mp
uses slot 0 for missing joints such as the tail. Missing motion cannot be
recovered. DL transfers combine extra pivots and adjust the pelvis to match
the scaled ankle midpoint. Individual feet can slide. The specialized DL
commands above provide additional corrections for specific actions.

Output is a standalone motion file. Conversion preserves key timings and
loop data, drops gameplay triggers and auxiliary metadata, and does not
install the result. Check available space before installation. Absolute
channels can increase file size.

Run `./Test-Hero.ps1` in PowerShell with the Wrench games directory as
an optional argument to check all 30 directions. The checker scans
ratchet_seqs folders or populated embedded slots, encodes each motion in
memory, then decodes and compares timing, loop, rotations and sparse
channels. Repeated clips across levels count separately. These checks
do not establish visual accuracy or game engine compatibility.
