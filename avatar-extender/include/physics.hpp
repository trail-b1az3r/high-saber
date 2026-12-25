#pragma once
// What the maker of an avatar set up with Dynamic Bone: which bones swing, how, and what they bump into. Works without the game.
#include <filesystem>
#include <set>
#include <string>
#include <vector>

#include "vector.hpp"

namespace AvatarExtender {
    struct Key { float time, value, in, out; };
    /// How a setting changes along a row of bones. Without keys it is 1 everywhere.
    struct Curve { std::vector<Key> keys; float At(float time) const; };

    /// The way from the avatar's topmost object down to one: which child, and what it is called
    struct Step { int index; std::string name; };
    using Path = std::vector<Step>;

    struct Collider { Path path; bool plane; int direction; Vec center; bool inside; float radius, height, radius2; };

    struct Bone { Path path; int parent; Vec position; Quat rotation; float scale; };

    struct Row {
        std::vector<Bone> bones;
        /// The bone that everything hangs on stays where the body has it. This is what holds that one, and the script's own object.
        Path holder;
        /// For the last bones: where a point beyond them is, in their own space
        struct Tip { int bone; Vec offset; };
        std::vector<Tip> tips;
        float rate, damping, elasticity, stiffness, inert, friction, radius;
        Curve dampings, elasticities, stiffnesses, inerts, frictions, radii;
        Vec gravity, force;
        int freeze;
        std::vector<int> colliders;
    };

    /// One object of the avatar as its maker left it, inside of the one above. The topmost is first, and each comes after the one above it.
    struct Joint { Path path; std::string name; int parent; Vec position; Quat rotation; float scale; };

    struct Physics {
        std::string root;
        std::vector<Row> rows;
        std::vector<Collider> colliders;
        std::vector<Joint> joints;
        /// How many of the rows the maker set up. The rest were added by AddJiggle.
        size_t made = 0;
    };

    /// Throws std::runtime_error when the file can't be read. Rows are empty when the avatar has no Dynamic Bone.
    Physics ReadPhysics(std::filesystem::path const& avatar);

    /// Whether a bone is one of those that jiggle: breasts and the bottom
    bool Jiggles(std::string const& name);
    /// Rows for the breasts and bottom when the maker gave them none, so that they bounce. strength: 1 as it comes, 0 for none, up to 2 for more.
    void AddJiggle(Physics& physics, float strength);

    /// The parts of a row that aren't the body's own bones, each hanging on the one above it. held: the numbers of the body's bones in the row.
    std::vector<Row> Apart(Row const& row, std::set<int> const& held);

    /// Where something is in the world
    struct Pose { Vec position; Quat rotation; float scale = 1; };

    /// A row of bones that swings
    class Swing {
    public:
        explicit Swing(Row row);
        /// Everything as the maker placed it, without speed
        void Reset(Pose const& holder);
        /// On by some seconds. colliders: where each collider of the avatar is now.
        void Move(Pose const& holder, std::vector<Collider> const& kinds, std::vector<Pose> const& colliders, float seconds);
        /// For each bone: how it is turned inside of the one above
        std::vector<Quat> const& Turns() const { return turns; }
        /// Where bones that share the one above belong in it. For others the place never changes.
        std::vector<std::pair<int, Vec>> const& Places() const { return places; }
        Row const& Settings() const { return row; }
        /// Where the points are, for tests
        std::vector<Vec> Points() const;

    private:
        struct Point { int parent, bone; Vec offset; float damping, elasticity, stiffness, inert, friction, radius; Vec at, speed, rest; Quat turn; float scale; };
        void Rest(Pose const& holder);
        void Step(Pose const& holder, Vec moved, std::vector<Collider> const& kinds, std::vector<Pose> const& colliders, float share);
        void Turn(Pose const& holder);

        Row row;
        std::vector<Point> points;
        std::vector<int> children, only;
        std::vector<Quat> turns, turned;
        std::vector<std::pair<int, Vec>> places;
        Vec pulled;
        Pose last;
        bool started = false;
    };
}
