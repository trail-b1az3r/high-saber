#include "core/draw.hpp"

#include <zlib.h>

#include <algorithm>
#include <array>
#include <cmath>
#include <numbers>

namespace HighSaber::Draw {
    static constexpr double Turn = 2 * std::numbers::pi;

    Canvas::Canvas(int w, int h, double scale) : width(static_cast<int>(w * scale)), height(static_cast<int>(h * scale)), scale(scale), pixels(static_cast<size_t>(width) * height * 4) {}

    void Canvas::Blend(int x, int y, Color c, double cover) {
        double a = c.a * std::clamp(cover, 0.0, 1.0);
        if (a <= 0 || x < 0 || y < 0 || x >= width || y >= height) return;
        auto p = &pixels[(static_cast<size_t>(y) * width + x) * 4];
        double under = p[3] / 255.0, all = a + under * (1 - a);
        float const parts[] = {c.r, c.g, c.b};
        for (int i = 0; i < 3; i++) p[i] = static_cast<uint8_t>(std::lround((parts[i] * a + p[i] / 255.0 * under * (1 - a)) / all * 255));
        p[3] = static_cast<uint8_t>(std::lround(all * 255));
    }

    void Canvas::Fill(std::vector<Point> const& corners, Color color) {
        constexpr int Lines = 5;
        std::vector<double> cover(width), cuts;
        for (int y = 0; y < height; y++) {
            std::fill(cover.begin(), cover.end(), 0);
            for (int line = 0; line < Lines; line++) {
                double at = y + (line + 0.5) / Lines;
                cuts.clear();
                for (size_t i = 0; i < corners.size(); i++) {
                    auto a = corners[i], b = corners[(i + 1) % corners.size()];
                    a.y *= scale; b.y *= scale;
                    if ((a.y <= at) != (b.y <= at)) cuts.push_back((a.x + (b.x - a.x) * (at - a.y) / (b.y - a.y)) * scale);
                }
                std::sort(cuts.begin(), cuts.end());
                for (size_t i = 0; i + 1 < cuts.size(); i += 2) {
                    double from = std::clamp(cuts[i], 0.0, static_cast<double>(width)), to = std::clamp(cuts[i + 1], 0.0, static_cast<double>(width));
                    for (int x = static_cast<int>(from); x < width && x < to; x++) cover[x] += (std::min(to, x + 1.0) - std::max(from, static_cast<double>(x))) / Lines;
                }
            }
            for (int x = 0; x < width; x++) if (cover[x] > 0) Blend(x, y, color, cover[x]);
        }
    }

    void Canvas::Line(std::vector<Point> const& points, double lineWidth, Color color, bool closed) {
        // The most any part covers a pixel, so corners aren't drawn twice
        std::vector<float> cover(static_cast<size_t>(width) * height);
        double half = lineWidth * scale / 2;
        for (size_t i = 0; i + (closed ? 0 : 1) < points.size(); i++) {
            auto a = points[i], b = points[(i + 1) % points.size()];
            a.x *= scale; a.y *= scale; b.x *= scale; b.y *= scale;
            double dx = b.x - a.x, dy = b.y - a.y, length = dx * dx + dy * dy;
            int left = std::max(0, static_cast<int>(std::min(a.x, b.x) - half - 1)), right = std::min(width - 1, static_cast<int>(std::max(a.x, b.x) + half + 1));
            int top = std::max(0, static_cast<int>(std::min(a.y, b.y) - half - 1)), bottom = std::min(height - 1, static_cast<int>(std::max(a.y, b.y) + half + 1));
            for (int y = top; y <= bottom; y++) for (int x = left; x <= right; x++) {
                double px = x + 0.5 - a.x, py = y + 0.5 - a.y, along = length > 0 ? std::clamp((px * dx + py * dy) / length, 0.0, 1.0) : 0;
                auto& most = cover[static_cast<size_t>(y) * width + x];
                most = std::max(most, static_cast<float>(half + 0.5 - std::hypot(px - along * dx, py - along * dy)));
            }
        }
        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++) if (auto c = cover[static_cast<size_t>(y) * width + x]; c > 0) Blend(x, y, color, c);
    }

    void Canvas::Disc(Point middle, double radius, Color color) { Line({middle, middle}, radius * 2, color); }

    void Canvas::Ring(Point middle, double radius, double ringWidth, double part, Color color) {
        if (part <= 0) return;
        std::vector<Point> around;
        int steps = std::max(2, static_cast<int>(160 * std::min(1.0, part)));
        for (int i = 0; i <= steps; i++) {
            double angle = Turn * std::min(1.0, part) * i / steps;
            around.push_back({middle.x + std::sin(angle) * radius, middle.y - std::cos(angle) * radius});
        }
        Line(around, ringWidth, color);
    }

    static void Big(std::string& out, uint32_t value) { for (int i = 3; i >= 0; i--) out.push_back(static_cast<char>(value >> (8 * i))); }

    std::string Canvas::Png() const {
        std::string out = "\x89PNG\r\n\x1a\n";
        auto chunk = [&](std::string const& name, std::string const& data) {
            Big(out, data.size());
            auto body = name + data;
            out += body;
            Big(out, crc32(0, reinterpret_cast<Bytef const*>(body.data()), body.size()));
        };
        std::string head;
        Big(head, width);
        Big(head, height);
        head += std::string("\x08\x06\0\0\0", 5);
        chunk("IHDR", head);
        std::string raw;
        raw.reserve((static_cast<size_t>(width) * 4 + 1) * height);
        for (int y = 0; y < height; y++) {
            raw.push_back(0);
            raw.append(reinterpret_cast<char const*>(At(0, y)), static_cast<size_t>(width) * 4);
        }
        uLongf length = compressBound(raw.size());
        std::string packed(length, '\0');
        if (compress2(reinterpret_cast<Bytef*>(packed.data()), &length, reinterpret_cast<Bytef const*>(raw.data()), raw.size(), Z_BEST_SPEED) != Z_OK) return "";
        packed.resize(length);
        chunk("IDAT", packed);
        chunk("IEND", "");
        return out;
    }

    // ---- the pentagram, drawn like skillStar in the website's progress.js ----

    static Point At(Point middle, double angle, double size) { return {middle.x + std::sin(angle) * size, middle.y - std::cos(angle) * size}; }

    /// Prestige 0 is a circle. Then a shape with one more corner each time, and from 6 on stars.
    static void Prestige(Canvas& canvas, int prestige, Point middle, double size, Color fill, Color edge) {
        if (prestige <= 0) {
            canvas.Disc(middle, size * 0.7, fill);
            canvas.Ring(middle, size * 0.7, 1.5, 1, edge);
            return;
        }
        prestige = std::min(prestige, 50);
        bool star = prestige >= 6;
        int corners = star ? prestige - 2 : prestige + 2, points = corners * (star ? 2 : 1);
        std::vector<Point> shape;
        // A square stands on its side, everything else on a point
        for (int i = 0; i < points; i++) shape.push_back(At(middle, (prestige == 2 ? Turn / 8 : 0) + i * Turn / points, star && i % 2 ? size * 0.5 : size));
        canvas.Fill(shape, fill);
        canvas.Line(shape, 1.5, edge, true);
    }

    std::string SkillStar(Profile const& profile) {
        Canvas canvas(StarWidth, StarHeight, 1.6);
        constexpr Point middle{210, 190};
        constexpr double ring = 132, tip = 116, inner = tip * 0.382, step = Turn / 5;
        Color const white{1, 1, 1};
        // 20% is the typical mix and reaches half way out
        auto reach = [&](size_t i) { return inner + (tip - inner) * std::clamp(profile.skills[i].share / 0.4, 0.0, 1.0); };
        auto star = [&](auto size) {
            std::vector<Point> shape;
            for (size_t i = 0; i < 5; i++) {
                shape.push_back(At(middle, i * step, size(i)));
                shape.push_back(At(middle, (i + 0.5) * step, inner));
            }
            return shape;
        };
        canvas.Disc(middle, ring, {0, 0, 0, 0.2f});
        canvas.Ring(middle, ring, 7, 1, {0.165f, 0.11f, 0.227f});
        if (profile.needed > 0) canvas.Ring(middle, ring, 7, static_cast<double>(profile.into) / profile.needed, {1, 0.482f, 1});
        canvas.Line(star([&](size_t) { return tip; }), 1.2, {1, 1, 1, 0.33f}, true);
        auto shape = star(reach);
        canvas.Fill(shape, {1, 0.122f, 1, 0.3f});
        canvas.Line(shape, 1.8, white, true);
        for (size_t i = 0; i < 5; i++) {
            auto at = At(middle, i * step, reach(i));
            auto c = SkillColors[i];
            canvas.Disc(at, 7, {0.106f, 0.071f, 0.149f});
            canvas.Disc(at, 5, {c[0], c[1], c[2]});
        }
        Prestige(canvas, profile.prestige, middle, 25, {0.725f, 0.227f, 1}, white);
        return canvas.Png();
    }

    std::string PrestigeShape(int prestige) {
        Canvas canvas(54, 54, 3);
        Prestige(canvas, prestige, {27, prestige == 1 ? 31.0 : 27.0}, 25, {0.725f, 0.227f, 1}, {1, 1, 1});
        return canvas.Png();
    }

    std::string MapTriangle(Stars const& stars) {
        // BeatLeader's triangle ends at 15 stars too
        constexpr double most = 15, tip = 100, step = Turn / 3;
        Canvas canvas(200, 180, 1.6);
        constexpr Point middle{100, 65};
        // Tech, accuracy and pass, clockwise from the top left
        std::array<double, 3> const values{stars.tech, stars.acc, stars.pass};
        std::array<size_t, 3> const colors{4, 0, 1};
        auto corner = [&](size_t i, double part) { return At(middle, (static_cast<double>(i) - 0.5) * step, tip * part); };
        auto all = [&](auto part) { return std::vector<Point>{corner(0, part(0)), corner(1, part(1)), corner(2, part(2))}; };
        // Small ones stay visible
        auto reach = [&](size_t i) { return 0.06 + 0.94 * std::clamp(values[i] / most, 0.0, 1.0); };
        canvas.Fill(all([](size_t) { return 1.0; }), {1, 1, 1, 0.07f});
        for (double part : {0.5, 1.0}) canvas.Line(all([&](size_t) { return part; }), part < 1 ? 1 : 2, {1, 1, 1, part < 1 ? 0.2f : 0.5f}, true);
        for (size_t i = 0; i < 3; i++) canvas.Line({middle, corner(i, 1)}, 1, {1, 1, 1, 0.2f});
        auto shape = all(reach);
        canvas.Fill(shape, {1, 0.122f, 1, 0.45f});
        canvas.Line(shape, 2.5, {1, 1, 1}, true);
        for (size_t i = 0; i < 3; i++) {
            auto const& c = SkillColors[colors[i]];
            canvas.Disc(corner(i, reach(i)), 5, {c[0], c[1], c[2]});
        }
        return canvas.Png();
    }

    std::string Glyph(std::string const& name) {
        Canvas canvas(64, 64, 2);
        Color const white{1, 1, 1};
        if (name == "disc") canvas.Disc({32, 32}, 31, white);
        else if (name == "rim") canvas.Ring({32, 32}, 30, 3, 1, white);
        else if (name == "clan") {
            // A flag on its pole
            canvas.Line({{14, 7}, {14, 57}}, 5, white);
            canvas.Fill({{16, 9}, {54, 9}, {44, 22}, {54, 35}, {16, 35}}, white);
        } else if (name == "runs") {
            // Two sabers crossed
            for (double side : {-1.0, 1.0}) {
                canvas.Line({{32 + side * 25, 7}, {32 - side * 11, 43}}, 4, white);
                canvas.Line({{32 - side * 16, 48}, {32 - side * 24, 56}}, 7, white);
            }
        } else if (name == "link") {
            // A page that opens elsewhere
            canvas.Line({{28, 14}, {12, 14}, {12, 52}, {50, 52}, {50, 36}}, 6, white);
            canvas.Line({{28, 36}, {52, 12}}, 6, white);
            canvas.Line({{37, 10}, {54, 10}, {54, 27}}, 6, white);
        } else if (name == "ask") {
            // A star with a plus: this map wants to be ranked
            std::vector<Point> star;
            for (int i = 0; i < 10; i++) star.push_back(At({28, 30}, i * Turn / 10, i % 2 ? 11 : 25));
            canvas.Fill(star, white);
            canvas.Line(star, 4, white, true);
            canvas.Line({{50, 41}, {50, 59}}, 5, white);
            canvas.Line({{41, 50}, {59, 50}}, 5, white);
        } else if (name == "rise") canvas.Fill({{32, 10}, {59, 52}, {5, 52}}, white);
        else if (name == "fall") canvas.Fill({{32, 54}, {59, 12}, {5, 12}}, white);
        else if (name == "done") canvas.Line({{10, 34}, {26, 50}, {55, 15}}, 9, white);
        else if (name == "lock" || name == "chains") {
            bool const chained = name == "chains";
            auto lock = [&](double size) {
                auto at = [&](double x, double y) { return Point{32 + (x - 32) * size, 32 + (y - 32) * size}; };
                std::vector<Point> bow{at(20, 32)};
                for (int i = 0; i <= 12; i++) bow.push_back(At(at(32, 20), Turn * (i / 24.0 - 0.25), 12 * size));
                bow.push_back(at(44, 32));
                canvas.Line(bow, 6 * size, white);
                std::vector<Point> const body{at(15, 32), at(49, 32), at(49, 56), at(15, 56)};
                canvas.Fill(body, white);
                canvas.Line(body, 5 * size, white, true);
            };
            lock(chained ? 0.9 : 1);
            if (!chained) {
                Color const hole{0, 0, 0, 1};
                canvas.Disc({32, 42}, 4, hole);
                canvas.Line({{32, 43}, {32, 50}}, 4, hole);
            } else for (double side : {-1.0, 1.0}) {
                // Two chains over it: links from the front and from their edge in turn, with a dark rim to stand out from the lock
                double const length = std::hypot(54.0, 40.0), dx = side * 54 / length, dy = 40 / length;
                auto at = [&](double along, double across) { return Point{32 + dx * along - dy * across, 34 + dy * along + dx * across}; };
                auto link = [&](double middle, double width, Color color) {
                    std::vector<Point> ring;
                    for (int i = 0; i < 24; i++) {
                        double angle = Turn * i / 24;
                        ring.push_back(at(middle + (std::sin(angle) > 0 ? 3 : -3) + std::sin(angle) * 4.5, std::cos(angle) * 4.5));
                    }
                    canvas.Line(ring, width, color, true);
                };
                Color const rim{0.1f, 0.04f, 0.14f}, steel{1, 0.55f, 0.48f};
                for (double middle : {-24.0, 0.0, 24.0}) link(middle, 7.5, rim);
                for (double middle : {-12.0, 12.0}) canvas.Line({at(middle - 7, 0), at(middle + 7, 0)}, 7.5, rim);
                for (double middle : {-24.0, 0.0, 24.0}) link(middle, 3.2, steel);
                for (double middle : {-12.0, 12.0}) canvas.Line({at(middle - 7, 0), at(middle + 7, 0)}, 3.8, steel);
            }
        }
        return canvas.Png();
    }

    // ---- the accuracy so far, drawn like accuracyGraph in the website's app.js ----

    /// Room beside the line, so its ends aren't cut off
    static constexpr double ChartSide = 3;

    /// Nothing to show before the first note
    static size_t FirstNote(std::vector<double> const& graph) {
        size_t first = 0;
        while (first < graph.size() && !(graph[first] > 0 && graph[first] < 1)) first++;
        return first == graph.size() || first == 0 ? 0 : first - 1;
    }

    double PartOf(PlayedRun const& run, double second) {
        double const end = std::max(1.0, static_cast<double>(run.graph.size()) - 1);
        return (ChartSide + std::clamp(second / end, 0.0, 1.0) * (ChartWidth - 2 * ChartSide)) / ChartWidth;
    }

    std::optional<Moment> MomentAt(PlayedRun const& run, double part) {
        auto const& graph = run.graph;
        if (graph.size() < 2 || std::none_of(graph.begin() + 1, graph.end(), [](double v) { return v > 0; })) return std::nullopt;
        double const end = static_cast<double>(graph.size() - 1);
        auto const second = static_cast<size_t>(std::lround(std::clamp((part * ChartWidth - ChartSide) / (ChartWidth - 2 * ChartSide), 0.0, 1.0) * end));
        Moment moment{static_cast<int>(second)};
        // A second without a value has the one before it
        for (size_t i = second + 1; i-- > FirstNote(graph) && moment.accuracy <= 0;) moment.accuracy = graph[i];
        // On a long song a mark is wider than a second, and hard to point at exactly
        double const near = std::max(0.75, end / 100);
        for (auto const& m : run.mistakes) {
            double const time = std::clamp(m.time, 0.0, end), away = time - static_cast<double>(second);
            if (away <= near) moment.mistakes++;
            if (std::abs(away) <= near) (m.kind == "bad" ? moment.badCuts : m.kind == "bomb" ? moment.bombs : moment.misses)++;
        }
        return moment;
    }

    std::optional<Chart> AccuracyChart(PlayedRun const& run) {
        auto const& graph = run.graph;
        if (graph.size() < 2) return std::nullopt;
        std::vector<double> values;
        for (size_t i = 1; i < graph.size(); i++) if (graph[i] > 0) values.push_back(graph[i]);
        if (values.empty()) return std::nullopt;
        // The first notes jump about, and would squash the rest
        auto settled = values.begin() + static_cast<std::ptrdiff_t>(std::min<size_t>(10, values.size() / 4));
        double least = std::min(0.99, *std::min_element(settled, values.end())), low = std::max(0.0, std::floor((least - 0.01) * 50) / 50), end = static_cast<double>(graph.size() - 1);
        size_t const first = FirstNote(graph);
        double begins = values.front();
        constexpr double top = 4, floor = ChartHeight - 4;
        auto x = [&](double t) { return ChartSide + std::clamp(t / end, 0.0, 1.0) * (ChartWidth - 2 * ChartSide); };
        auto y = [&](double v) { return top + (1 - (std::clamp(v, low, 1.0) - low) / (1 - low)) * (floor - top); };
        Canvas canvas(ChartWidth, ChartHeight, 1.5);
        for (double part : {0.0, 0.5, 1.0}) canvas.Line({{0, y(low + (1 - low) * part)}, {ChartWidth, y(low + (1 - low) * part)}}, 1.5, {0.247f, 0.169f, 0.333f});
        for (auto const& m : run.mistakes) {
            Color color = m.kind == "bad" ? Color{1, 0.843f, 0.416f} : m.kind == "bomb" ? Color{0.561f, 0.78f, 1} : Color{1, 0.545f, 0.478f};
            canvas.Line({{x(m.time), floor - 20}, {x(m.time), floor}}, 2.5, color);
        }
        std::vector<Point> line;
        for (size_t i = first; i < graph.size(); i++) line.push_back({x(static_cast<double>(i)), y(graph[i] > 0 ? graph[i] : begins)});
        canvas.Line(line, 4, {1, 0.302f, 1});
        return Chart{canvas.Png(), low, end};
    }

    std::string PostShape(int number) {
        constexpr int size = 64;
        Canvas canvas(size, size, 3);
        Point const middle{size / 2.0, size / 2.0};
        int const points = 2 + std::clamp(number, 1, 48);
        bool const star = points > 6;
        auto const& c = SkillColors[static_cast<size_t>(std::max(0, number - 1)) % SkillColors.size()];
        // A dark tile with round corners, so a shape stands out on any background
        std::vector<Point> tile;
        for (int corner = 0; corner < 4; corner++) for (int i = 0; i <= 8; i++) {
            double angle = Turn / 4 * (corner + i / 8.0), reach = size / 2.0 - 7;
            tile.push_back({middle.x + (corner < 2 ? reach : -reach) + std::sin(angle) * 6.5, middle.y + (corner == 1 || corner == 2 ? reach : -reach) - std::cos(angle) * 6.5});
        }
        canvas.Fill(tile, {c[0] * 0.2f + 0.04f, c[1] * 0.2f + 0.02f, c[2] * 0.2f + 0.05f});
        auto shape = [&](double reach) {
            std::vector<Point> corners;
            int const all = points * (star ? 2 : 1);
            // A triangle's middle is lower than the middle of the room it takes
            Point const at{middle.x, middle.y + (points == 3 ? 4 : points == 5 ? 1.5 : 0)};
            for (int i = 0; i < all; i++) corners.push_back(At(at, i * Turn / all + (points == 4 ? Turn / 8 : 0), star && i % 2 ? reach * 0.68 : reach));
            return corners;
        };
        canvas.Fill(shape(23), {c[0], c[1], c[2]});
        canvas.Fill(shape(13), {c[0] * 0.35f, c[1] * 0.35f, c[2] * 0.35f});
        return canvas.Png();
    }

    std::string Spinner() {
        // Pixel by pixel: with a colour that changes all the way round, pieces next to each other would show their seams
        constexpr int size = 200;
        constexpr double middle = size / 2.0, reach = 82, half = 11, around = Turn * 0.75;
        std::vector<uint8_t> pixels(size * size * 4);
        Point const head{middle + std::sin(around) * reach, middle - std::cos(around) * reach};
        for (int y = 0; y < size; y++) for (int x = 0; x < size; x++) {
            double dx = x + 0.5 - middle, dy = y + 0.5 - middle, angle = std::atan2(dx, -dy);
            if (angle < 0) angle += Turn;
            double t = angle / around, cover = angle <= around ? std::clamp(half + 0.5 - std::abs(std::hypot(dx, dy) - reach), 0.0, 1.0) * t : 0;
            // A round end where it is brightest
            double end = std::clamp(half + 0.5 - std::hypot(x + 0.5 - head.x, y + 0.5 - head.y), 0.0, 1.0);
            if (end > cover) { cover = end; t = 1; }
            // The website's violet to its pink
            auto* pixel = &pixels[(static_cast<size_t>(y) * size + x) * 4];
            pixel[0] = static_cast<uint8_t>(255 * (0.75 + 0.25 * t));
            pixel[1] = static_cast<uint8_t>(255 * (0.55 - 0.25 * t));
            pixel[2] = 255;
            pixel[3] = static_cast<uint8_t>(255 * cover);
        }
        return Canvas(size, size, std::move(pixels)).Png();
    }

    // ---- GIF ----

    namespace {
        struct Bytes {
            std::string const& data;
            size_t at = 0;
            bool broken = false;
            int Byte() {
                if (at >= data.size()) { broken = true; return 0; }
                return static_cast<uint8_t>(data[at++]);
            }
            int Short() { int low = Byte(); return low | Byte() << 8; }
            std::string Blocks() {
                std::string all;
                for (int size; (size = Byte()) && !broken;) {
                    if (at + size > data.size()) { broken = true; break; }
                    all.append(data, at, size);
                    at += size;
                }
                return all;
            }
            std::vector<std::array<uint8_t, 3>> Colors(int flags) {
                std::vector<std::array<uint8_t, 3>> colors(size_t{2} << (flags & 7));
                for (auto& c : colors) for (auto& part : c) part = static_cast<uint8_t>(Byte());
                return colors;
            }
        };

        /// The colour numbers a GIF packs with LZW
        std::vector<uint8_t> Unpack(std::string const& packed, int smallest, size_t count) {
            std::vector<uint8_t> out;
            out.reserve(count);
            int const clear = 1 << smallest;
            std::array<int, 4096> before{};
            std::array<uint8_t, 4096> last{};
            std::array<uint8_t, 4097> word{};
            int size = smallest + 1, next = clear + 2, previous = -1;
            uint8_t first = 0;
            uint32_t bits = 0;
            int have = 0;
            for (size_t at = 0; out.size() < count;) {
                while (have < size) {
                    if (at >= packed.size()) return out;
                    bits |= static_cast<uint32_t>(static_cast<uint8_t>(packed[at++])) << have;
                    have += 8;
                }
                int code = static_cast<int>(bits & ((1u << size) - 1)), letters = 0;
                bits >>= size;
                have -= size;
                if (code == clear) { size = smallest + 1; next = clear + 2; previous = -1; continue; }
                if (code == clear + 1) return out;
                if (code > next || (code == next && previous < 0) || (previous < 0 && code >= clear)) return out;
                int part = code;
                // The one that is only being made now: the last word and its own first letter
                if (code == next) { word[letters++] = first; part = previous; }
                while (part >= clear) { word[letters++] = last[part]; part = before[part]; }
                word[letters++] = first = static_cast<uint8_t>(part);
                while (letters > 0 && out.size() < count) out.push_back(word[--letters]);
                if (previous >= 0 && next < 4096) {
                    before[next] = previous;
                    last[next] = first;
                    if (++next == 1 << size && size < 12) size++;
                }
                previous = code;
            }
            return out;
        }
    }

    std::string StillOfGif(std::string const& gif) {
        if (!gif.starts_with("GIF87a") && !gif.starts_with("GIF89a")) return "";
        Bytes in{gif, 6};
        int width = in.Short(), height = in.Short(), flags = in.Byte(), clear = -1;
        in.Byte(); in.Byte();
        if (in.broken || width < 1 || height < 1 || width > 1024 || height > 1024) return "";
        std::vector<std::array<uint8_t, 3>> colors;
        if (flags & 0x80) colors = in.Colors(flags);
        while (!in.broken) {
            int kind = in.Byte();
            if (kind == 0x21) {
                int about = in.Byte();
                auto data = in.Blocks();
                if (about == 0xF9 && data.size() >= 4) clear = data[0] & 1 ? static_cast<uint8_t>(data[3]) : -1;
                continue;
            }
            if (kind != 0x2C) return "";
            int left = in.Short(), top = in.Short(), w = in.Short(), h = in.Short(), own = in.Byte();
            if (own & 0x80) colors = in.Colors(own);
            int smallest = in.Byte();
            if (in.broken || w < 1 || h < 1 || w > 1024 || h > 1024 || smallest < 1 || smallest > 11) return "";
            auto numbers = Unpack(in.Blocks(), smallest, static_cast<size_t>(w) * h);
            if (numbers.empty()) return "";
            std::vector<int> rows;
            if (own & 0x40) for (auto [from, step] : {std::pair{0, 8}, {4, 8}, {2, 4}, {1, 2}}) for (int y = from; y < h; y += step) rows.push_back(y);
            else for (int y = 0; y < h; y++) rows.push_back(y);
            std::vector<uint8_t> pixels(static_cast<size_t>(width) * height * 4);
            for (size_t i = 0; i < numbers.size(); i++) {
                int x = left + static_cast<int>(i % w), y = top + rows[i / w];
                if (x >= width || y >= height || numbers[i] == clear || numbers[i] >= colors.size()) continue;
                auto to = &pixels[(static_cast<size_t>(y) * width + x) * 4];
                std::copy(colors[numbers[i]].begin(), colors[numbers[i]].end(), to);
                to[3] = 255;
            }
            return Canvas(width, height, std::move(pixels)).Png();
        }
        return "";
    }
}
