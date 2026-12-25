#pragma once
// Hands that hold the saber: where the wrist goes on the handle, a fist around it, and arms that reach there. Works without the game.
// Space is Unity's: x right, y up, z forward. A saber points along its z, and the middle of its handle is a little behind its own place.
#include <array>
#include <optional>
#include <vector>

#include "physics.hpp"

namespace AvatarExtender {
    /// The rotation whose z looks along a direction, with its y as near to up as it can be
    Quat Facing(Vec forward, Vec up);
    /// A turn by an angle in radians around an axis of length 1
    Quat Around(Vec axis, float angle);

    /// Where each joint of an avatar stands as its maker left it, in the space of its topmost object
    std::vector<Pose> Standing(std::vector<Joint> const& joints);

    /// The bones of a human that matter here, as numbers of joints. Fingers: thumb, index, middle, ring and little, three each, from the hand out. -1 where there is none.
    struct Arm { int upper = -1, lower = -1, hand = -1; std::array<int, 15> fingers; Arm() { fingers.fill(-1); } };

    /// How a hand is held on its saber, in the saber's own space: the wrist is at middle - reach * the avatar's scale, and the hand is turned by turn.
    /// middle is in meters, as sabers are. reach is in the avatar's own size.
    struct Grip { Vec middle; Vec reach; Quat turn; };

    /// sign: -1 for the left hand, 1 for the right. standing: from Standing.
    Grip GripOf(std::vector<Pose> const& standing, Arm const& arm, float sign);

    /// The local turns of the fingers in a fist around a handle: joint number and turn. Fingers that are bent already are left as they are.
    std::vector<std::pair<int, Quat>> Fist(std::vector<Joint> const& joints, std::vector<Pose> const& standing, Arm const& arm, float sign);

    /// Two bones from a shoulder, of lengths a and b, whose end has to be at a place. way: where the elbow goes. The elbow's place and the end's, which is short of it when too far.
    std::pair<Vec, Vec> Reach(Vec from, float a, float b, Vec to, Vec way);

    /// An arm as its maker left it, in the avatar's own space: how its three bones are turned, and from each bone to the next
    struct ArmRest { Quat upper, lower, hand; Vec upperWay, lowerWay; };
    /// How an arm is turned to hold a saber, in the world: the forearm takes half of the wrist's turn around it, and twist bones on it the rest.
    struct Holding { Quat upper, lower, hand; Vec axis; float twist; Vec elbow, wrist; };
    /// root: how the avatar's topmost object is turned, and its scale. saber: where the saber is. shoulder: where the upper arm is, and a and b its bones' lengths now.
    /// facing: where the body looks, turned around up only. sign: -1 for the left arm, 1 for the right.
    Holding Hold(ArmRest const& rest, Grip const& grip, Quat root, float scale, Pose const& saber, Vec shoulder, float a, float b, Quat facing, float sign);

    /// The part of a turn that goes around an axis, as an angle in radians
    float TwistAround(Quat turn, Vec axis);

    /// The turn of a whole avatar around up and its move, so that what stands at a camera stands where the head of the player was.
    /// For replays, where the head of the player isn't where the camera is.
    Pose Moved(Pose const& avatar, Pose const& camera, Pose const& head);

    /// Turns a pose around up only: what is left of where it looks
    Quat Upright(Quat q);
}
