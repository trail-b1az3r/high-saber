#pragma once
// Pictures the mod makes itself: the skill pentagram, the accuracy over a song, and the still of an animated profile picture.
#include <cstdint>
#include <optional>
#include <string>
#include <vector>

#include "core/client.hpp"

namespace HighSaber::Draw {
    struct Point { double x, y; };
    struct Color { float r, g, b, a = 1; };

    class Canvas {
    public:
        /// Everything is given in width × height, and drawn `scale` times as large
        Canvas(int width, int height, double scale);
        /// By the even-odd rule
        void Fill(std::vector<Point> const& corners, Color color);
        void Line(std::vector<Point> const& points, double width, Color color, bool closed = false);
        void Disc(Point middle, double radius, Color color);
        /// Clockwise from the top. `part` 1 is the whole circle
        void Ring(Point middle, double radius, double width, double part, Color color);
        std::string Png() const;
        int Width() const { return width; }
        int Height() const { return height; }
        uint8_t const* At(int x, int y) const { return &pixels[(static_cast<size_t>(y) * width + x) * 4]; }

        /// A picture that is already there
        Canvas(int width, int height, std::vector<uint8_t> pixels) : width(width), height(height), scale(1), pixels(std::move(pixels)) {}

    private:
        void Blend(int x, int y, Color color, double cover);
        int width, height;
        double scale;
        std::vector<uint8_t> pixels;
    };

    /// The size the pentagram is laid out in, the same as on the website
    constexpr int StarWidth = 420, StarHeight = 376;
    std::string SkillStar(Profile const& profile);

    struct Chart {
        std::string png;
        /// The accuracy at the bottom. The top is 100%
        double low = 0;
        /// How long the run was, in seconds
        double end = 0;
    };
    /// The picture of a post: the first has a triangle, and each one after it a side more. After the hexagon come stars, with a point more each
    std::string PostShape(int number);
    /// Three quarters of a circle that fades out, to be turned while something loads
    std::string Spinner();
    /// How much of a map is tech (top left), accuracy (top right) and passing (bottom), like BeatLeader's skill triangle
    std::string MapTriangle(Stars const& stars);
    /// The shape in the middle of the pentagram, on its own
    std::string PrestigeShape(int prestige);
    /// A white picture for a button: clan, runs or link. Also disc and rim, for a round picture
    std::string Glyph(std::string const& name);
    constexpr int ChartWidth = 700, ChartHeight = 200;
    /// Empty when there is nothing to show
    std::optional<Chart> AccuracyChart(PlayedRun const& run);

    /// What the chart shows at one place
    struct Moment {
        /// In seconds. The accuracy is known for whole ones
        int time = 0;
        /// The accuracy so far. 0 before the first note
        double accuracy = 0;
        /// All mistakes until then
        int mistakes = 0;
        /// Those that are marked right there
        int misses = 0, badCuts = 0, bombs = 0;
    };
    /// `part` of the way from the left edge of the chart to the right one. Empty when there is no chart
    std::optional<Moment> MomentAt(PlayedRun const& run, double part);
    /// The other way round: the part of the way where a second is
    double PartOf(PlayedRun const& run, double second);

    /// The first picture of a GIF as a PNG, which is all the game can load. Empty when it is no GIF or a broken one.
    std::string StillOfGif(std::string const& gif);
}
