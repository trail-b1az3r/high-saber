# DynamicBones

A mod for Beat Saber 1.40.8 on Quest. Hair, skirts and tails of `.avatar` files swing, as their makers set up with Dynamic Bone. It works beside the CustomAvatars mod, which has to be installed.

The game doesn't have Dynamic Bone's scripts, so Unity drops them when an avatar is loaded. This mod reads their settings from the avatar's file, looks for the avatar the other mod shows, and turns the bones itself. It contains no code of Dynamic Bone: `src/physics.cpp` is written from what the settings mean.

- Supported: damping, elasticity, stiffness, inert, friction and radius with their curves, end length and offset, gravity, force, frozen axes, exclusions, blend weight, several roots in one script, and round, bar-shaped and plane colliders.
- Not supported: switching off at a distance, and scripts that animations change while playing.
- Bones of the body itself are left to the CustomAvatars mod. Avatars without Dynamic Bone don't swing.

`build.sh` builds `DynamicBones.qmod`. `test/run.sh some.avatar` tests the parts that don't need the game, and says what is set up in an avatar.
