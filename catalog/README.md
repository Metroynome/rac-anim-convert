# Moby bone counts

This snapshot covers the local NTSC-U extractions. Each row identifies a model occurrence or class record. Repeated IDs preserve level, mission, armor and archive variants. Counts include every declared joint, including helper joints. Matching counts alone do not establish skeleton compatibility.

| Game | Source build | Positive | Zero | Unresolved |
|---|---|---:|---:|---:|
| [Ratchet & Clank](rac1.csv) | rac_scus_971_99 | 970 | 623 | 182 |
| [Going Commando](rac2.csv) | gc_scus_972_68_v200 | 506 | 738 | 321 |
| [Up Your Arsenal](rac3.csv) | uya_scus_973_53 | 480 | 696 | 385 |
| [Deadlocked](rac4.csv) | dl_scus_974_65 | 2,809 | 1,670 | 741 |
| [Size Matters](rac5.csv) | SCUS-97615 | 372 | 1,628 | 1 |
| [Secret Agent Clank](rac6.csv) | SCUS-97623 | 298 | 6,408 | 0 |

## Interpreting the rows

- RAC1–4 use Wrench MobyClass definitions and the joint count byte at core offset `0x08`. Names come from the corresponding librac identification CSVs or librac4 moby header. Hex IDs are oClasses. Named slot IDs refer to separate armor, wrench or online tables. Paths are relative to the Wrench build.
- A blank Bones field means no count was verified. **No core** marks a definition without its own core file. **Class only** marks an identifier without a matched definition. **Mesh only** marks RAC2 and RAC3 standalone armor or wrench meshes with no moby joint header. These may use another model's skeleton.
- RAC5 and RAC6 include static geometry so that unskinned objects are searchable. These are model records, including scenery. Hex IDs are asset signatures. Use the source path and byte offset together to locate an occurrence under the game's extraction root.
- RAC5 uses the Size Matters viewer model index and GDE payloads. Skinned models use the count after the `0x44444444` skeleton marker. Both joint and default transform tables were bounds checked. ShieldSphere has an unresolved `0x10000006` layout.
- RAC6 uses cooked GEOB records. The SKHD count must agree with the BONS size at 76 bytes per joint. Geometry without a SKEL chunk is listed as static.

## Retargeting references

| Game | Model | ID | Bones |
|---|---|---|---:|
| RAC3 | Campaign Ratchet | 0x0000 | 111 |
| RAC3 | Multiplayer Ratchet | 0x171c | 86 |
| RAC3 | Multiplayer Nefarious | 0x1e69 | 86 |
| RAC3 | Mylon Dr. Nefarious | 0x1afd | 85 |
| RAC4 | Armor slots 0–16 | armors:000 through armors:016 | 107 |
| RAC4 | Ratchet skin | 0x251c | 69 |
| RAC4 | Player Ratchet | 0x2752 | 69 |
