# AvatarExtender

A mod for Beat Saber 1.40.8 on Quest that works beside the CustomAvatars mod, which has to be installed. It was called DynamicBones before. If DynamicBones is still installed, AvatarExtender switches it off, but you can remove it.

## What it does

- **Hands and fingers:** left to CustomAvatars as it moves them. AvatarExtender doesn't pose them, bend the fingers or make the arms longer.
- **Replays:** Replay4Vivify moves the sabers to where the player's hands were and keep the player's head in the game's `PlayerTransforms`, but the CustomAvatars mod puts the avatar at the camera. AvatarExtender moves the avatar to where the player's head was, turned as it was. Replay4Vivify's own figure for the third-person camera is hidden while a custom avatar is worn. A head that CustomAvatars hid by shrinking it, for the view from the eyes, is shown again while the camera is somewhere else.
- **Dynamic Bone:** hair, skirts and tails swing as their makers set up with Dynamic Bone. The game doesn't have Dynamic Bone's scripts, so Unity drops them when an avatar is loaded. This mod reads their settings from the avatar's file and turns the bones itself. It contains no code of Dynamic Bone: `src/physics.cpp` is written from what the settings mean.
  - Supported: damping, elasticity, stiffness, inert, friction and radius with their curves, end length and offset, gravity, force, frozen axes, exclusions, blend weight, several roots in one script, and round, bar-shaped and plane colliders.
  - Not supported: switching off at a distance, and scripts that animations change while playing.
- **Jiggle:** bones for breasts and bottoms (names with breast, bust, boob, oppai, butt or glute in them) that the maker didn't give Dynamic Bone get springy settings of their own, so they lag behind, bounce and settle.

## Settings

`settings.txt` in the mod's folder (`ModData/com.beatgames.beatsaber/Mods/avatarextender/`) is written the first time the game starts with the mod. Changes count once the avatar is put on again, or the game starts again.

| Line | What it does |
|---|---|
| `jiggle=1` | How much the jiggle bones bounce: 0 for not at all, up to 2 |
| `replays=on` | In replays, the avatar where the player was and the replay's own figure hidden |

`hands=` and `longer=` lines from earlier versions are ignored.

## Building and testing

`build.sh` builds `AvatarExtender-b<BUILD>.qmod`, where `BUILD` is the build's number. CI gives each build its run number, so its downloads are AvatarExtender-b1, -b2 and so on.

`test/run.sh some.avatar` tests the parts that don't need the game, such as the swinging and the jiggle. It also says what is set up in an avatar. Nothing in `src/main.cpp`, the part that talks to the game, can be tested without a headset.
