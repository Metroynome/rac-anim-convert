## Deadlocked squat to UYA multiplayer

`dl-squat` writes a standalone UYA animation with 17 keys and the original
two ticks per key. The input is the Deadlocked **skin** (0x251c), which has
98 embedded clips. The player core (0x2752) has only two. Slot 88 (0x58)
corresponds to state 149 (0x95) in the prototype Hero state initializer.
The retail pose and foot motion support that identification.

```powershell
$games = "../../Horizon/wrench/games"
$dl = "$games/dl_scus_974_65/moby_classes/unsorted/9500/core.bin"
$uya = "$games/uya_scus_973_53/moby_classes/unsorted/5916/core.bin"
dotnet run -- dl-squat $dl $uya squat.bin
dotnet run -- inspect sequence squat.bin rac3
```

[Four-skeleton comparison](catalog/dl-squat-to-uya.csv) lists zero-based joints.
Deadlocked campaign armor 0 keeps joints 0–12 and 51–106 in multiplayer,
renumbered to 0–12 and 13–68. Every retained parent matches. Joint 12
changes local Z from 731.49 to 610.72. The 38 removed joints descend from
the head. Armor slots 5–15 have additional local translation differences.
UYA keeps 86 of 111 joints. The campaign columns document correspondence
only. This command reads and writes multiplayer animations.

The cross-game map uses limb hierarchy and bind positions. Multiple rows
per target indicate combined local rotations. The two extra Deadlocked
shoulder branches (57 and 58) are omitted. UYA supplies face, ears and tail
from its first idle key. Tail pitch is adjusted for ground clearance.
Hip translations keep both feet planted using the target leg lengths.
This constraint is specific to the squat. It would erase intended motion
in a walk or jump. Deadlocked sparse channels, triggers, gameplay logic
and weapon layers are not transferred.

The local emulator preview used a separate temporary RAM setup with
eight ticks per key, both arm weights zero and head idle neutralized.
The CLI does not install this preview. The existing ten-key `uya-preview`
command cannot fit this clip.

## Hip sway taunt

Use `dotnet run -- dl-sway $dl $uya sway.bin` with the same cores for
Deadlocked slot 90 (0x5a), prototype state 151 (0x97). This produces
61 keys. The step and sway use the animated pelvis translation and
foot positions calculated from the source skeleton. The target foot
paths are scaled by 1.4 and clamped at ground level. The local test
used keys 0, 2, …, 60 with eight ticks per key to fit the preview slot.

## Scorpion Flail swing loop

Run `dotnet run -- dl-flail $dl $uya flail.bin` with the same two cores.
The prototype flail attack initializer selects sequence 0x32 for stage 2.
The retail skin has 16 keys in this loop, each two ticks long. Both feet
use the planted stance correction. The output contains body motion only.
It does not spawn the flail, simulate the chain or install attack logic.

## Wrench toss candidate

Deadlocked campaign core 0x23f7 slot 104 (0x68) has 51 keys. Its right
hand rises, opens, and closes again. This identification is based on
motion. The prototype special idle table does not confirm a trigger for
this slot. The 69-joint skin lacks the slot.

```powershell
$campaign = "$games/dl_scus_974_65/moby_classes/unsorted/9207/core.bin"
$wrench = "$games/uya_scus_973_53/moby_classes/unsorted/6315/core.bin"
dotnet run -- dl-wrench $campaign $uya toss-body.bin
dotnet run -- dl-wrench-prop $campaign $uya $wrench toss-wrench.bin
```

Both commands write standalone UYA clips. The first reduces the 107-joint
source through the 69-joint mapping before conversion to 86 joints.
The second builds an original 13-joint UYA wrench track. It uses wrist 31
and an estimated center of mass, release at key 11, catch at 29 and one
full revolution. Its arc and timing are approximations. Play both tracks
in sync with the wrench equipped and the arm overlays disabled. The test
on Bakisi used even keys 0 through 50 at four ticks per key. The resulting
26-key preview fits the borrowed slots. Reload to clear the RAM edits.
