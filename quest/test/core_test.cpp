// Runs the mod's own recording, upload and network code on a PC, against a real HighSaber server.
// Built and started by test/run.sh.
#include "libcurl/shared/curl.h"
#include <sched.h>
#include <sys/resource.h>
#include <sys/syscall.h>
#include <arpa/inet.h>
#include <sys/socket.h>
#include <unistd.h>

#include <array>
#include <chrono>
#include <future>
#include <thread>
#include <algorithm>
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <fstream>
#include <iostream>

#include "core/background.hpp"
#include "core/bsrp.hpp"
#include "core/avatar.hpp"
#include "core/client.hpp"
#include "core/draw.hpp"
#include "core/http.hpp"
#include "core/curve.hpp"
#include "core/news.hpp"
#include "core/playlist.hpp"
#include "core/replay.hpp"
#include "core/sabers.hpp"
#include "core/uploads.hpp"
#include "core/update.hpp"
#include "core/zip.hpp"

using namespace HighSaber;
namespace fs = std::filesystem;

static int failures = 0;
template <class A, class B>
static void Same(char const* what, A const& got, B const& expected) {
    if (got == expected) return;
    failures++;
    std::cerr << "FAILED " << what << ": got \"" << got << "\", expected \"" << expected << "\"\n";
}

static constexpr int Notes = 60, Missed = 5, Bad = 9, Bomb = 12;

static Replay Sample(std::string const& hash) {
    Replay r;
    r.info = {"0.1.0", "1.40.8", "1", "1", "Someone", "oculus", "Oculus", "Quest 3", "Touch", hash, "Söng", "Mapper", "Expert"};
    r.info.mode = "Standard";
    r.info.modifiers = "GN";
    r.info.jumpDistance = 18;
    r.info.height = 1.7f;
    for (int i = 0; i < Notes; i++) {
        NoteEvent n;
        n.id = 30000 + (i % 4) * 1000 + (i % 2) * 10 + 1;
        n.spawnTime = 1 + i * 0.5f;
        n.eventTime = n.spawnTime + 0.7f;
        n.result = i == Missed ? NoteResult::Miss : i == Bad ? NoteResult::Bad : i == Bomb ? NoteResult::Bomb : NoteResult::Good;
        if (i == Bomb) n.id = 30000 + 1000 + 30 + 8;
        n.cut = {true, i != Bad, true, false, 20, i % 2 == 0, {0, -1, 0}, i % 2, 0, 0, {0, 1, 0}, {1, 0, 0}, 0.01f, 0, 1.2f, 1.1f};
        r.notes.push_back(n);
    }
    for (int i = 0; i < 1600; i++) {
        float t = i * 0.02f;
        r.frames.push_back({t, 50, {{0, 1.7f, 0}, {}}, {{-0.3f, 1 + std::sin(t), 0.2f}, {}}, {{0.3f, 1 - std::sin(t), 0.2f}, {}}});
    }
    r.walls.push_back({110, 5.5f, 5, 4});
    r.pauses.push_back({3, 6});
    r.heights.push_back({1.7f, 0});
    r.leftOffset.position.z = 0.1f;
    return r;
}

static std::string Content(fs::path const& path) {
    std::ifstream file(path, std::ios::binary);
    return {std::istreambuf_iterator<char>(file), {}};
}
static void Put(fs::path const& path, std::string const& bytes) {
    fs::create_directories(path.parent_path());
    std::ofstream(path, std::ios::binary) << bytes;
}

/// A server that takes the connection and then nothing more, like one behind a tunnel that died
static void TestStalled() {
    int listener = socket(AF_INET, SOCK_STREAM, 0);
    sockaddr_in at{};
    at.sin_family = AF_INET;
    at.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
    socklen_t size = sizeof(at);
    // A fixed small buffer: the system would make it larger bit by bit, so that the upload never quite stood still
    int small = 64 << 10;
    setsockopt(listener, SOL_SOCKET, SO_RCVBUF, &small, sizeof(small));
    Same("listens", bind(listener, reinterpret_cast<sockaddr*>(&at), size) == 0 && listen(listener, 4) == 0 && getsockname(listener, reinterpret_cast<sockaddr*>(&at), &size) == 0, true);
    auto url = "http://127.0.0.1:" + std::to_string(ntohs(at.sin_port)) + "/";
    auto took = [&](size_t bytes, Http::Patience patience) {
        auto start = std::chrono::steady_clock::now();
        Same("no answer", Http::Upload(url, "", std::string(bytes, 'x'), patience).status, 0);
        return std::chrono::duration<double>(std::chrono::steady_clock::now() - start).count();
    };
    double stalled = took(64 << 20, {1, 60, 60}), silent = took(100, {30, 1, 30});
    std::cout << "Gave up on a stalled upload after " << stalled << " s, on a silent server after " << silent << " s" << std::endl;
    // Newer versions than the mod's own 8.5 first fill a buffer of theirs, 64 KB each second, and count that as sent: 14 to 23 s were seen
    double most = curl_version_info(CURLVERSION_NOW)->version_num < 0x080600 ? 6 : 40;
    Same("gives up on an upload that stands still", stalled > 0.9 && stalled < most, true);
    Same("gives up on a server that never answers", silent > 0.9 && silent < 6, true);
    close(listener);
}

static void TestUpdate(std::string const& address, fs::path const& folder) {
    for (auto [newer, older] : {std::pair{"0.0.1-dev.r20", "0.0.1-dev.r19"}, {"0.0.1-dev.r100", "0.0.1-dev.r99"}, {"0.1.27", "0.0.1-dev.r26"}, {"0.1.100", "0.1.27"}, {"0.2.101", "0.1.100"}, {"0.0.1", "0.0.1-dev.r99"}, {"0.0.2-dev.r1", "0.0.1"}, {"1.0.0", "0.9.9"}}) {
        Same(newer, IsNewer(newer, older), true);
        Same(older, IsNewer(older, newer) || IsNewer(newer, newer), false);
    }
    Server const server{address, ""};
    Same("no mod for another game", GetModUpdate(server, "1.29.1").status, 404);
    auto update = GetModUpdate(server, "1.40.8");
    Same("the newest mod", update.value.has_value(), true);
    if (!update.value) return;
    auto file = GetModFile(server, *update.value);
    Same("the whole mod", static_cast<int64_t>(file.body.size()), update.value->size);
    Same("a file cut short", GetModFile(server, {"", update.value->file, update.value->size + 1}).Ok(), false);

    auto const& qmod = file.body;
    auto json = Unzip(qmod, "mod.json", 1 << 20), library = Unzip(qmod, "libhighsaber.so", 64 << 20);
    auto game = json.substr(json.find("1.40.8_"), 11);
    auto root = folder / "update", mod = root / "mods/libhighsaber.so", packages = root / "Packages", own = root / "own", mine = packages / game / "highsaber_v1";
    fs::remove_all(root);
    std::string const now = "0.0.1-dev.r1";
    auto another = [&](std::string const& running) { return std::make_unique<Updater>(mod, packages, own, running, "1.40.8"); };
    auto needs = [&](char const* version) {
        for (auto id : {"beatsaber-hook", "paper2_scotland2", "custom-types", "bsml", "metacore", "songcore"})
            Put(packages / game / id / "mod.json", std::string("{\"id\":\"") + id + "\",\"version\":\"" + version + "\"}");
        // The real versions of what the mod is built with
        for (auto [id, real] : {std::pair{"beatsaber-hook", "6.4.9"}, {"paper2_scotland2", "4.9.0"}, {"custom-types", "0.18.9"}, {"bsml", "0.4.99"}, {"metacore", "1.99.0"}, {"songcore", "1.1.99"}})
            if (!*version) Put(packages / game / id / "mod.json", std::string("{\"id\":\"") + id + "\",\"version\":\"" + real + "\"}");
    };
    Same("no library to replace", another(now)->Install(qmod, *update.value).empty(), false);
    Put(mod, "old");
    Put(mine / "mod.json", "{\"id\":\"highsaber\",\"version\":\"0.0.1-dev.r1\"}");
    Put(mine / "libhighsaber.so", "old");
    Same("other mods are unknown", another(now)->Install(qmod, *update.value).starts_with("It needs a newer"), true);
    needs("0.0.1");
    Same("other mods are too old", another(now)->Install(qmod, *update.value).starts_with("It needs a newer"), true);
    needs("");
    auto damaged = qmod;
    damaged[damaged.size() / 2] ^= 1;
    Same("a damaged file", another(now)->Install(damaged, *update.value).empty(), false);
    Same("another version than announced", another(now)->Install(qmod, {"9.9.9", "", 0}).empty(), false);
    Same("another game", Updater(mod, packages, own, now, "1.40.6").Install(qmod, *update.value).empty(), false);
    Same("nothing changed so far", Content(mod) + Content(mine / "libhighsaber.so"), "oldold");

    Same("the update", another(now)->Install(qmod, *update.value), "");
    Same("the new library", Content(mod) == library && Content(mine / "libhighsaber.so") == library, true);
    Same("the mod manager's note", Content(mine / "mod.json") == json, true);

    // It works
    auto const next = update.value->version;
    auto first = another(next);
    first->Starting();
    first->Works();
    for (int i = 0; i < 5; i++) another(next)->Starting();
    Same("it stays", Content(mod) == library && !another(next)->Refused(next) && !fs::exists(own / "previous.so"), true);

    // It never reaches the menu
    Put(mod, "old");
    Same("once more", another(now)->Install(qmod, *update.value), "");
    another(now)->Works();
    another(next)->Starting();
    another(next)->Starting();
    Same("two tries", Content(mod) == library, true);
    another(next)->Starting();
    Same("the old one is back", Content(mod), "old");
    Same("and the new one isn't tried again", another(now)->Refused(next), true);
}

static void Addresses() {
    Same("ip", NormalizeAddress(" 192.168.1.5 "), "http://192.168.1.5:7490");
    Same("ip and port", NormalizeAddress("192.168.1.5:80/"), "http://192.168.1.5:80");
    Same("name", NormalizeAddress("MyPC"), "http://mypc:7490");
    Same("internet", NormalizeAddress("me.example.net"), "https://me.example.net");
    Same("full", NormalizeAddress("https://me.example.net:8443/maps?x=1"), "https://me.example.net:8443");
    Same("http on the internet", NormalizeAddress("http://me.example.net"), "http://me.example.net");
    Same("Tailscale address", NormalizeAddress("100.101.102.103"), "http://100.101.102.103:7490");
    auto tailnet = Candidates("home-pc.tail1234.ts.net");
    Same("Tailscale name, served", tailnet[0], "https://home-pc.tail1234.ts.net");
    Same("Tailscale name, the PC itself", tailnet.size() == 2 ? tailnet[1] : "", "http://home-pc.tail1234.ts.net:7490");
    Same("typed with https", Candidates("https://home-pc.tail1234.ts.net").size(), 1u);
    for (auto bad : {"", "   ", "ftp://x.y", "a b!c", "user@host", "host:", "host:99999", "host:x", "http://", ":7490", "[::1]"}) Same(bad, NormalizeAddress(bad), "");
}

static std::string Bytes(std::vector<int> const& list) { return {list.begin(), list.end()}; }

static void Pictures(fs::path const& folder) {
    // 3 × 2 in red, green and see-through: codes of 3 bits, clear 4, end 5
    auto gif = "GIF89a" + Bytes({3, 0, 2, 0, 0x81, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255, 9, 9, 9, 0x21, 0xF9, 4, 1, 0, 0, 2, 0, 0x2C, 0, 0, 0, 0, 3, 0, 2, 0, 0, 2, 3, 0x44, 0x02, 0x05, 0, 0x3B});
    auto still = Draw::StillOfGif(gif);
    Same("a GIF becomes a PNG", still.starts_with("\x89PNG"), true);
    Same("no GIF", Draw::StillOfGif("GIF89a") + Draw::StillOfGif("hello"), "");
    // Broken ones must not crash
    for (size_t i = 0; i < gif.size(); i++) {
        Draw::StillOfGif(gif.substr(0, i));
        for (int with : {0, 1, 7, 12, 127, 128, 255}) {
            auto other = gif;
            other[i] = static_cast<char>(with);
            Draw::StillOfGif(other);
        }
    }
    unsigned seed = 1;
    for (int run = 0; run < 3000; run++) {
        auto other = gif.substr(0, gif.size() - 6) + static_cast<char>(1 + run % 11);
        for (int block = 0; block < 6; block++) {
            other.push_back(static_cast<char>(200));
            for (int i = 0; i < 200; i++) other.push_back(static_cast<char>((seed = seed * 1103515245 + 12345) >> 16));
        }
        Draw::StillOfGif(other);
    }
    Same("no chart without notes", Draw::AccuracyChart({true, {0, 0, 0}, {}}).has_value(), false);
    Same("no chart without a run", Draw::AccuracyChart({}).has_value(), false);
    PlayedRun run{true, {0, 0, 1}, {{20, "miss"}, {90, "bad"}, {91, "bomb"}, {500, "miss"}}, 108, 109};
    for (int i = 0; i < 180; i++) run.graph.push_back(0.93 + 0.03 * std::sin(i / 15.0) - 0.4 / (i + 4));
    auto chart = Draw::AccuracyChart(run);
    Same("chart from", chart ? chart->low : -1, 0.88);
    Same("chart until", chart ? chart->end : -1, 182.0);
    auto at = [&run](double second) { return Draw::MomentAt(run, (3 + second / 182 * 694) / 700).value_or(Draw::Moment{-1}); };
    Same("where a second is", std::abs(Draw::PartOf(run, 91) - 0.5) < 1e-9, true);
    Same("the time pointed at", at(90).time, 90);
    Same("the accuracy there", at(90).accuracy, run.graph[90]);
    Same("mistakes until there", at(60).mistakes, 1);
    Same("a miss right there", at(20).misses, 1);
    Same("no miss a little later", at(24).misses, 0);
    Same("a bad cut and a bomb", at(90).badCuts * 10 + at(90).bombs, 11);
    Same("past the end is the end", at(500).time * 10 + at(500).misses, 1821);
    Same("before the start is the start", at(-9).time, 0);
    Same("no accuracy before the first note", Draw::MomentAt({true, {0, 0, 0, 0.9, 0.8}, {}}, 0).value_or(Draw::Moment{0, 1}).accuracy, 0.0);
    Same("a gap keeps the last accuracy", Draw::MomentAt({true, {0, 0.9, 0, 0.8, 0.7}, {}}, 0.5).value_or(Draw::Moment{}).accuracy, 0.9);
    Same("no moment without notes", Draw::MomentAt({true, {0, 0, 0}, {}}, 0.5).has_value(), false);
    Profile p;
    p.skills = {{{5453, 0.135}, {712, 0.2}, {464, 0.168}, {310, 0.161}, {1095, 0.334}}};
    p.into = 110; p.needed = 480;
    fs::create_directories(folder);
    if (chart) std::ofstream(folder / "chart.png", std::ios::binary) << chart->png;
    for (int prestige : {0, 1, 2, 7}) {
        p.prestige = prestige;
        std::ofstream(folder / ("star" + std::to_string(prestige) + ".png"), std::ios::binary) << Draw::SkillStar(p);
    }
    std::ofstream(folder / "gif.png", std::ios::binary) << still;
}

static void NewsTexts() {
    setenv("TZ", "UTC", 1);
    tzset();
    // Friday 1 January 2027, 21:05 to Monday 1 February
    NewsItem event{"tech", "Tech", "", 0, 1798837500, 1801515900, 7}, post{"", "Post", "", 1798837500};
    int64_t const day = 86400;
    Same("before", News::Deadline(event, event.starts - 2 * day), "Starts Friday 1 January, 9:05 PM (in 2 days)\nDeadline Monday 1 February, 9:05 PM");
    Same("during", News::Deadline(event, event.ends - 90 * 60), "Deadline Monday 1 February, 9:05 PM (in 1 hour)");
    Same("the last minute", News::Deadline(event, event.ends - 5), "Deadline Monday 1 February, 9:05 PM (in 1 minute)");
    Same("after", News::Deadline(event, event.ends), "Ended Monday 1 February, 9:05 PM");
    Same("a post", News::Deadline(post, event.ends), "Friday 1 January");
    Same("states", static_cast<int>(News::StateOf(event, event.starts - 1)) * 100 + static_cast<int>(News::StateOf(event, event.starts)) * 10 + static_cast<int>(News::StateOf(event, event.ends)), 12);
    Same("file name", News::PlaylistFile("better-tech"), "HighSaber_better-tech.bplist");
    Same("no way out of the folder", News::PlaylistFile("../../a b"), "HighSaber_______a_b.bplist");
}

/// A zip that packs nothing, so that every byte of it is known
static std::string Zipped(std::vector<std::pair<std::string, std::string>> const& files) {
    auto little = [](size_t value, int count) { std::string out; for (int i = 0; i < count; i++) out += i < 8 ? static_cast<char>(value >> (8 * i)) : 0; return out; };
    std::string out, list;
    for (auto& [name, text] : files) {
        auto sizes = little(0, 4) + little(text.size(), 4) + little(text.size(), 4) + little(name.size(), 2) + little(0, 2);
        list += "PK\1\2" + little(20, 2) + little(20, 2) + little(0, 8) + sizes + little(0, 10) + little(out.size(), 4) + name;
        out += "PK\3\4" + little(20, 2) + little(0, 8) + sizes + name + text;
    }
    return out + list + "PK\5\6" + little(0, 4) + little(files.size(), 2) + little(files.size(), 2) + little(list.size(), 4) + little(out.size(), 4) + little(0, 2);
}

static void EventPlaylists(fs::path const& folder) {
    std::string const a(40, 'a'), b(40, 'B'), c(40, 'c'), d(40, 'd');
    auto maps = Playlist::Read(R"({"playlistTitle":"x","songs":[{"hash":")" + a + R"(","key":"2C7D6","songName":"Up/../Down: \"Söng\"","levelAuthorName":"M?"},{"hash":")" + b +
        R"(","songName":"Second"},{"hash":")" + a + R"("},{"hash":"../../etc"},{"levelid":"BeatSaber"},7,{"hash":")" + c + R"(","key":"../1","songName":"Third"},{"hash":")" + d + R"(","key":"4"}]})");
    Same("each map once, only by hash", maps.size(), 4u);
    if (maps.size() != 4) return;
    Same("hash in small letters", maps[1].hash, std::string(40, 'b'));
    Same("folder of a map", Playlist::FolderOf(maps[0]), "2c7d6 (Up..Down Söng - M)");
    Same("folder without a key", Playlist::FolderOf(maps[2]), c + " (Third - )");
    Same("cut between letters", Playlist::FolderOf({a, "1", "x" + [] { std::string s; for (int i = 0; i < 40; i++) s += "ö"; return s; }(), ""}).size(), 1u + 2 + 59 + 3 + 1);
    for (auto broken : {"", "[]", "{", "{\"songs\":5}"}) Same("no playlist", Playlist::Read(broken).size(), 0u);

    auto levels = folder / "levels";
    auto good = Zipped({{"Info.dat", "{}"}, {"song.egg", "la"}, {"empty.txt", ""}, {"../out.txt", "no"}, {"inside/", ""}, {"inside/a.dat", "no"}, {"/abs", "no"}});
    Same("unpacked", Playlist::Unpack(good, levels, "one"), "");
    Same("its files", fs::exists(levels / "one/Info.dat") && fs::file_size(levels / "one/song.egg") == 2 && fs::exists(levels / "one/empty.txt"), true);
    Same("nothing elsewhere", std::distance(fs::directory_iterator(levels / "one"), fs::directory_iterator()) == 3 && std::distance(fs::directory_iterator(levels), fs::directory_iterator()) == 1, true);
    Same("no map", Playlist::Unpack(Zipped({{"song.egg", "la"}}), levels, "two"), "The download is no map.");
    Same("no zip", Playlist::Unpack("<html>", levels, "two"), "The download is no map.");
    auto damaged = Zipped({{"song.egg", "la"}, {"Info.dat", "{}"}});
    damaged.replace(damaged.rfind("PK\1\2") + 42, 1, "\xFF");
    Same("damaged", Playlist::Unpack(damaged, levels, "two"), "The download is damaged.");
    Same("nothing half", fs::exists(levels / "two") || fs::exists(levels / "two.part"), false);

    std::vector<int> steps;
    auto fetch = [&](Playlist::Map const& map) { return map.hash == maps[1].hash ? Playlist::Zip{404, ""} : Playlist::Zip{200, good}; };
    auto result = Playlist::Install(maps, levels, fetch, [&](int done) { steps.push_back(done); });
    Same("three of four", result.added * 10 + static_cast<int>(result.failed.size()), 31);
    Same("steps", steps == std::vector{0, 1, 2, 3}, true);
    Same("says what is missing", Playlist::Summary(result), "3 maps downloaded. Missing: Second. The map isn't on BeatSaver anymore.");
    result = Playlist::Install(maps, levels, fetch, [](int) {});
    Same("not a second time", result.had * 10 + result.added, 30);
    int asked = 0;
    fs::remove_all(levels);
    result = Playlist::Install(maps, levels, [&](Playlist::Map const&) { asked++; return Playlist::Zip{}; }, [](int) {});
    Same("without internet it soon stops", asked * 10 + static_cast<int>(result.failed.size()), 24);
    Same("and says so", Playlist::Summary(result), "Missing: Up..Down Söng, Second, Third and 1 more. BeatSaver can't be reached.");
    Same("all there", Playlist::Summary({0, 9}), "You have all of its maps.");
    Same("some new", Playlist::Summary({1, 8}), "1 map downloaded, you had the other 8.");
}

/// The panel is 74 wide and 82 high, as in ui/news.cpp
static void NewsPlace() {
    {
        // From inside of the curve, at places all around it: what is pointed at there and back
        bool all = true;
        for (float x : {-150.f, -40.f, 0.f, 97.f, 122.f, 169.f}) for (float y : {-40.f, 25.f}) {
            std::array<float, 3> from{12, -20, -130};
            auto at = Curve::Bend(x, y, 140);
            float along[3] = {at[0] - from[0], at[1] - from[1], at[2] - from[2]};
            auto touch = Curve::Meet(from, {along[0] / 100, along[1] / 100, along[2] / 100}, 140);
            all = all && touch && std::abs(touch->x - x) < 0.01f && std::abs(touch->y - y) < 0.01f && std::abs(touch->times - 100) < 0.01f;
        }
        Same("the pointer meets a bent screen", all, true);
        auto flat = Curve::Meet({1, 2, -10}, {0.5f, 0, 1}, 0);
        Same("and a flat one", flat && flat->x == 6 && flat->y == 2, true);
        Same("not behind the player", Curve::Meet({0, 0, -10}, {0, 0, -1}, 0).has_value(), false);
    }
    Same("alone in the middle", News::LeftEdge({}, {}, 74, 41, 3), -37.f);
    // BeatLeader's two columns
    std::vector<News::Area> beatLeader{{-54, 18, -41, 41}, {21, 94, -41, 10}, {21, 93.5f, -9, 41}};
    Same("right of BeatLeader", News::LeftEdge(beatLeader, {}, 74, 41, 3), 97.f);
    Same("right of a window behind it", News::LeftEdge(beatLeader, {{100, 130, 0, 20}, {131, 140, -5, 0}}, 74, 41, 3), 143.f);
    Same("whatever the order", News::LeftEdge(beatLeader, {{131, 140, -5, 0}, {100, 130, 0, 20}}, 74, 41, 3), 143.f);
    Same("above it is free", News::LeftEdge(beatLeader, {{100, 130, 50, 80}}, 74, 41, 3), 97.f);
    Same("something left of it", News::LeftEdge({}, {{-200, -60, -40, 40}}, 74, 41, 3), -37.f);
    Same("no room anywhere", News::LeftEdge(beatLeader, {{90, 400, -40, 40}}, 74, 41, 3), 97.f);
}

/// A zip as small as they get: nothing in it is packed
static std::string StoredZip(std::vector<std::pair<std::string, std::string>> const& files) {
    std::string zip, list;
    auto little = [](size_t v, int n) { std::string out; for (int i = 0; i < n; i++) out += static_cast<char>(i < 8 ? v >> (8 * i) & 255 : 0); return out; };
    for (auto& [name, data] : files) {
        auto same = little(0, 4) + little(0, 4) + little(0, 4) + little(data.size(), 4) + little(data.size(), 4) + little(name.size(), 2) + little(0, 2);
        list += std::string("PK\1\2", 4) + little(20, 2) + little(20, 2) + same + little(0, 10) + little(zip.size(), 4) + name;
        zip += std::string("PK\3\4", 4) + little(20, 2) + same + name + data;
    }
    auto at = zip.size();
    return zip + list + std::string("PK\5\6", 4) + little(0, 4) + little(files.size(), 2) + little(files.size(), 2) + little(list.size(), 4) + little(at, 4) + little(0, 2);
}

/// A thread begins with the place in line and the cores of the one that made it, which on a headset is the game's own
static void Background() {
    cpu_set_t before, one;
    sched_getaffinity(0, sizeof(before), &before);
    int cores = CPU_COUNT(&before), first = 0;
    while (!CPU_ISSET(first, &before)) first++;
    CPU_ZERO(&one);
    CPU_SET(first, &one);
    std::promise<std::array<int, 3>> plain, behind;
    std::thread([&] {
        sched_param const high{1};
        bool real = sched_setscheduler(0, SCHED_FIFO, &high) == 0;
        sched_setaffinity(0, sizeof(one), &one);
        auto now = [] {
            cpu_set_t on;
            sched_getaffinity(0, sizeof(on), &on);
            return std::array{sched_getscheduler(0), CPU_COUNT(&on), getpriority(PRIO_PROCESS, static_cast<id_t>(syscall(SYS_gettid)))};
        };
        std::thread([&] { plain.set_value(now()); }).join();
        InBackground([&] { behind.set_value(now()); });
        Same("a plain thread takes over the game's place", plain.get_future().get()[0] == (real ? SCHED_FIFO : SCHED_OTHER), true);
    }).join();
    auto got = behind.get_future().get();
    Same("background work isn't real time", got[0], SCHED_OTHER);
    Same("it may use every core", got[1], cores);
    Same("it stands behind the game", got[2], 10);
}

int main(int count, char** args) {
    if (count < 7) return std::cerr << "core_test <server address> <server port> <folder> <https address> <its certificate> <another certificate>\n", 2;
    std::string address = args[1];
    int port = std::atoi(args[2]);
    fs::path folder = args[3];
    // Over https, only a server with a known certificate gets the scores
    Http::Init(args[6]);
    Same("https, unknown certificate", Http::Get(args[4], "", 5).status, 0);
    Http::Init(args[5]);
    Same("https, known certificate", Http::Get(args[4], "", 5).status, 200);
    Background();
    Addresses();
    NewsTexts();
    NewsPlace();
    EventPlaylists(folder / "playlists");
    Pictures(std::getenv("PICTURES") ? fs::path(std::getenv("PICTURES")) : folder / "pictures");

    // Finding and linking
    auto found = Discover(3000, port);
    Same("discovery finds the port", found.substr(found.rfind(':') + 1), std::to_string(port));
    Same("is HighSaber", IsHighSaber(address), true);
    Same("nothing there", IsHighSaber("http://127.0.0.1:9"), false);
    auto link = StartLink(address);
    Same("code length", link.value ? link.value->code.size() : 0, 6u);
    if (!link.value) return 1;
    Same("not linked yet", PollLink(address, link.value->poll).value->linked, false);
    Same("approve", Http::Post(address + "/api/link/approve", "", "").status != 200, true);
    auto approve = "curl -sf -H 'Content-Type: application/json' -d '{\"code\":\"" + link.value->code + "\",\"name\":\"Mod test\"}' " + address + "/api/link/approve >/dev/null";
    Same("approved", std::system(approve.c_str()), 0);
    auto linked = PollLink(address, link.value->poll);
    if (!linked.value || !linked.value->linked) return std::cerr << "FAILED linking\n", 1;
    Same("name", linked.value->name, "Mod test");
    Same("wrong secret", LinkWithSecret(address, "aaaa-\"aaa").status, 403);
    Same("unknown code", PollLink(address, "../me").status, 404);
    Server server{address, linked.value->token};
    Same("me", GetMe(server).value->name, "Mod test");
    Same("wrong key", GetMe({address, "nope"}).error, "This headset isn't linked.");

    // A recording made by this code, read by the server
    std::string hash = "0123456789abcdef0123456789abcdef01234567";
    auto replay = Sample(hash);
    auto bsor = EncodeBsor(replay);
    auto file = WriteBsrp({{"BSOR", bsor}, {"INFO", "{\"mod\":\"0.1.0\"}"}, {"ENVR", "{}"}});
    Same("a section is read back", ReadSection(file, "BSOR") == bsor && ReadSection(file, "INFO") == "{\"mod\":\"0.1.0\"}" && ReadSection(file, "ENVR") == "{}", true);
    Same("one that isn't there", ReadSection(file, "REES"), "");
    Same("a cut off file", ReadSection(file.substr(0, file.size() / 2), "ENVR") + ReadSection("BSRP", "INFO"), "");
    Same("a run from before says nothing", GetWorth(server, file).value.has_value(), false);

    // First while the server is out of reach, then for real
    std::vector<Uploads::State> states;
    Server now{"http://127.0.0.1:9", server.token};
    Uploads uploads(folder, [&] { return now; }, [&](Uploads::State const& s) { states.push_back(s); });
    Same("stored", uploads.Add(file), true);
    Same("kept while offline", uploads.SendAll(), 1);
    Same("says so", states.back().kind, Uploads::State::Waiting);
    now = server;
    Same("sent later", uploads.SendAll(), 0);
    Same("posted", states.back().kind, Uploads::State::Sent);
    if (!states.back().score) return std::cerr << "FAILED " << states.back().message << "\n", 1;
    auto score = *states.back().score;
    Same("misses", score.misses, 1);
    Same("bad cuts", score.badCuts, 1);
    Same("bombs", score.bombs, 1);
    Same("walls", score.walls, 1);
    Same("pauses", score.pauses, 1);
    Same("headset", score.headset, "Quest 3");
    Same("modifiers", score.modifiers, "GN");
    Same("where it was played", score.map.ends_with("standardexpert"), true);
    auto said = [](Change const& change) {
        std::string all;
        for (auto const& g : GainsOf(change)) all += g.now + "|" + g.by + "|" + std::to_string(g.way) + ";";
        return all;
    };
    Same("gains", said({1000.5, 1012.84, 15, 12, 3, 4, "US"}), "1012.84pp|12.34|1;Global #12|3|1;US #4|1|-1;");
    Same("nothing moved", said({5, 5.001, 2, 2, 0, 0, ""}), "5.00pp||0;Global #2||0;");
    Same("a strange country", said({0, 0, 0, 1, 0, 1, "<b>"}), "0.00pp||0;Global #1||0;Country #1||0;");
    Same("event score that beats", EventNews({"x", 2, true}), "#2 in the event. It replaces your best when the event ends");
    Same("event score that doesn't", EventNews({"x", 2, false}), "#2 in the event. Your best outside of it stays");
    Same("lower in the event", EventNews({"x", 0, false}), "Your best in the event stays");
    Same("player", score.player, "Mod test");
    Same("accuracy", score.accuracy > 0.8 && score.accuracy < 1, true);
    Same("the server's copy of the recording is ours", GetReplay(server, score.id).value == bsor, true);
    Same("no such replay", GetReplay(server, 999999).error, "There is no such replay.");

    // One the server refuses must not block the queue
    uploads.Add("rubbish");
    uploads.Add(file);
    Same("queue moves on", uploads.SendAll(), 0);
    Same("same recording, same score", states.back().score ? states.back().score->id : 0, score.id);
    Same("refused one is kept", fs::exists(folder / "refused") && !fs::is_empty(folder / "refused"), true);

    // Only a run that beats the best one is sent
    auto again = [&](int points) {
        return WriteBsrp({{"INFO", "{\"score\":" + std::to_string(points) + ",\"hash\":\"" + hash + "\",\"mode\":\"Standard\",\"difficulty\":\"Expert\",\"modifiers\":\"GN\",\"pauses\":0}"}, {"BSOR", bsor}});
    };
    Same("a lower one is stored", uploads.Add(again(score.baseScore - 1)), true);
    Same("and leaves the queue", uploads.SendAll(), 0);
    Same("without being sent", states.back().kind, Uploads::State::Lower);
    Same("what it had to beat", states.back().best.accuracy, score.accuracy);
    Same("a higher one is worth it", GetWorth(server, again(score.baseScore + 1)).value->send, true);
    Same("so is one on a map without scores", GetWorth(server, WriteBsrp({{"INFO", "{\"score\":1,\"hash\":\"feedfeed\",\"mode\":\"Standard\",\"difficulty\":\"Expert\"}"}})).value->send, true);

    // A run that wasn't finished: a BSOR, and only for its player
    auto half = replay;
    half.info.failTime = half.notes[half.notes.size() / 2].eventTime;
    half.notes.resize(half.notes.size() / 2);
    auto halfBsor = EncodeBsor(half);
    auto halfFile = WriteBsrp({{"INFO", "{\"score\":1,\"hash\":\"" + hash + "\",\"mode\":\"Standard\",\"difficulty\":\"Expert\"}"}, {"BSOR", halfBsor}});
    now.address = "http://127.0.0.1:9";
    Same("attempt stored", uploads.AddAttempt(halfFile, "restart"), true);
    Same("attempt kept while offline", uploads.SendAll(), 1);
    now = server;
    Same("attempt sent later", uploads.SendAll(), 0);
    Same("it was an attempt", states.back().kind == Uploads::State::Sent && states.back().attempt, true);
    if (!states.back().score) return std::cerr << "FAILED " << states.back().message << "\n", 1;
    auto attempt = *states.back().score;
    Same("restarted", attempt.failed && attempt.ending == "restart" && attempt.reached >= 0 && attempt.reached <= 1, true);
    Same("the attempt's recording is ours", GetReplay(server, attempt.id).value == halfBsor, true);
    auto runs = GetAttempts(server, hash, "Standard", "Expert", 1, 10);
    Same("both runs are listed", runs.value ? runs.value->scores.size() : 0, 2u);
    Same("and no more", runs.value ? runs.value->total : 0, 2);
    Same("a page of them", GetAttempts(server, hash, "Standard", "Expert", 1, 1).value->total, 2);
    Same("no attempts without a key", GetAttempts({address, "nope"}, hash, "Standard", "Expert", 1, 10).status, 401);

    // The avatar somebody wears
    auto wardrobe = folder / "CustomAvatars";
    fs::create_directories(wardrobe / "Avatars");
    auto put = [](fs::path const& path, std::string const& bytes) { std::ofstream(path, std::ios::binary) << bytes; };
    Same("no avatar without settings", FindAvatar(wardrobe).has_value(), false);
    put(wardrobe / "Avatars" / "Mi ku.v2.avatar", "abc");
    put(wardrobe / "settings.txt", "avatar=Mi ku.v2.avatar\neyeHeight=1.6\nscale=1\n");
    auto worn = FindAvatar(wardrobe);
    Same("the avatar", worn ? worn->name + "|" + std::to_string(worn->bytes) + "|" + worn->sha256 : "", "Mi ku.v2|3|ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
    for (auto text : {"avatar=\nscale=1", "avatar=gone.avatar", "avatar=../settings.txt"}) { put(wardrobe / "settings.txt", text); Same(text, FindAvatar(wardrobe).has_value(), false); }
    // Around the edges of a block and of what is read at once
    put(wardrobe / "a", ""); Same("nothing", Sha256(wardrobe / "a"), "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855");
    put(wardrobe / "a", std::string(56, 'a')); Same("56 bytes", Sha256(wardrobe / "a"), "b35439a4ac6f0948b6d6f9e3c6af0f5f590ce20f1bde7090ef7970686ec6738a");
    put(wardrobe / "a", std::string(65536, 'a')); Same("64 KiB", Sha256(wardrobe / "a"), "bf718b6f653bebc184e1479f1935b8da974d701b893afcf49e701f3e2f9f9c5a");
    put(wardrobe / "a", std::string(200001, 'a')); Same("200001 bytes", Sha256(wardrobe / "a"), "299c0ddb1d4e35143ab7ea9f57c435d09dc425da1ad5d941c7028a234f4af719");

    // ReeSabers presets
    auto mod = folder / "sabers" / "ReeSabers";
    fs::create_directories(mod / "Presets" / "More");
    auto write = [](fs::path const& path, std::string const& bytes) { std::ofstream(path, std::ios::binary) << bytes; };
    write(mod / "Presets" / "Plain One.json", "\xEF\xBB\xBF{ \"Modules\": [ ] }");
    write(mod / "Presets" / "Broken.reesaber", "PK\3\4 no zip");
    write(mod / "Presets" / "More" / "Other.reesaber", "{\"Roots\":[]}");
    write(mod / "Presets" / "Wrong.json", "{\"a\":1}");
    write(mod / "notes.json", "{}");
    auto presets = FindSaberPresets({mod, folder / "nowhere"});
    Same("presets", presets.size(), 4u);
    Same("a plain preset", ReadSaberPreset(mod / "Presets" / "Plain One.json"), "{\"Modules\":[]}");
    Same("no preset", ReadSaberPreset(mod / "Presets" / "Wrong.json") + ReadSaberPreset(mod / "Presets" / "Broken.reesaber") + ReadSaberPreset(mod / "nothing"), "");
    write(mod / "config.json", R"({"Version":1,"MenuPointer":"Broken","Hands":{"LeftSaber":{"Preset":"plain one.json"},"RightPreset":"x/Presets/More/Other.reesaber"},"Recent":["Broken"]})");
    auto choice = ChosenSabers({mod / "config.json", mod / "none.json"}, presets);
    Same("left and right", choice.left + "|" + choice.right, "Plain One|Other");
    Same("both hands", SaberSection(choice, presets), R"({"left":{"name":"Plain One","preset":{"Modules":[]}},"right":{"name":"Other","preset":{"Roots":[]}}})");
    write(mod / "config.json", R"({"CurrentPreset":"Other"})");
    choice = ChosenSabers({mod / "config.json"}, presets);
    Same("one for both", SaberSection(choice, presets), R"({"left":{"name":"Other","preset":{"Roots":[]}}})");
    Same("nothing chosen", SaberSection(ChosenSabers({}, presets), presets) + SaberSection({"Broken", "Gone"}, presets), "");
    write(mod / "config.json", R"({"Version":2,"Equipped":{"LeftSabers":[{"Enabled":false,"File":"Other.reesaber"},{"File":"Presets/Plain One.json"}],"RightSabers":[{"File":"Presets/More/Other.reesaber"}]}})");
    choice = ChosenSabers({mod / "config.json"}, presets);
    Same("newer settings with lists", choice.left + "|" + choice.right, "Plain One|Other");
    fs::create_directories(mod / "Settings" / "Deep");
    write(mod / "Settings" / "Deep" / "active.cfg", "{}");
    std::string settings;
    for (auto& file : FindSaberSettings({mod, folder / "nowhere"})) settings += file.filename().string() + " ";
    Same("settings anywhere but among the presets", settings, "active.cfg config.json notes.json ");
    Same("a single preset needs no choice", ChosenSabers({}, {presets[2]}).left, presets[2].name);
    write(mod / "Presets" / "Blocks.reesaber", StoredZip({{"preset.json", R"({"Roots":[{"Type":7,"Modules":[{"Config":{"MeshSettings":{"modelId":"a.obj"}}},{"Config":{"MeshSettings":{"modelId":"gone.obj"}}}]}]})"}, {"geometry/a.obj", "v 1"}}));
    write(mod / "Presets" / "Spikes.json", R"({"Roots":[{"Type":12,"Modules":[]}]})");
    write(mod / "config.json", R"({"CurrentPreset":"Other","Objects":{"Block":"Blocks","BombPreset":"Spikes"}})");
    presets = FindSaberPresets({mod});
    choice = ChosenSabers({mod / "config.json"}, presets);
    Same("notes and bombs are found by what they are", choice.left + "|" + choice.notes + "|" + choice.bombs, "Other|Blocks|Spikes");
    Same("with their models", SaberSection(choice, presets), R"({"left":{"name":"Other","preset":{"Roots":[]}},"notes":{"name":"Blocks","preset":{"Roots":[{"Type":7,"Modules":[{"Config":{"MeshSettings":{"modelId":"a.obj"}}},{"Config":{"MeshSettings":{"modelId":"gone.obj"}}}]}]},"models":{"a.obj":"diAx"}},"bombs":{"name":"Spikes","preset":{"Roots":[{"Type":12,"Modules":[]}]}}})");
    write(mod / "Presets" / "Tail.reesaber", StoredZip({{"preset.json", R"({"Modules":[{"ModuleId":"reezonate.simple-trail","Config":{"General":{"customTextureId":"t.png","opacityTextureId":"None"}}},{"ModuleId":"reezonate.blur-saber","Config":{"customTextureId":"b.png"}}]})"}, {"textures/t.png", "v 1"}, {"textures/b.png", "v 1"}}));
    Same("with the pictures of their trails", SaberSection({"Tail", "Tail"}, FindSaberPresets({mod})).ends_with(R"(,"pictures":{"t.png":"diAx"}}})"), true);
    for (int i = 7; i < count; i++) Same(args[i], ReadSaberPreset(args[i]).starts_with("{"), true);

    auto run = GetRun(server, score.id);
    Same("the run has its replay", run.value && run.value->replay && run.value->graph.size() > 20, true);
    Same("mistakes in the run", run.value ? run.value->mistakes.size() : 0, 3u);
    Same("average cut of each hand", run.value && run.value->left > 90 && run.value->left <= 115 && run.value->right > 90 && run.value->right <= 115, true);
    Same("a chart of it", run.value && Draw::AccuracyChart(*run.value).has_value(), true);
    Same("the run in numbers", run.value && run.value->stats && run.value->stats->jumpDistance == 18 && run.value->stats->left.cut[0] > 0 && run.value->stats->left.cut[0] <= 70 && run.value->stats->fcAccuracy > 0.5, true);
    Same("cuts by place", run.value && run.value->stats && std::any_of(run.value->stats->grid.begin(), run.value->stats->grid.end(), [](double v) { return v > 90 && v <= 115; }), true);
    Same("misses by hand", run.value && run.value->stats ? run.value->stats->left.misses + run.value->stats->right.misses : 0, 1);
    Same("nobody follows themselves", run.value && !run.value->isFriend, true);
    Same("not even when asked", !SetFriend(server, score.playerId, true).error.empty(), true);
    Same("no friend without a key", SetFriend({address, "nope"}, score.playerId, true).status, 401);
    Same("no friend nobody knows", SetFriend(server, 999999, true).status, 404);
    Same("a loading circle", Draw::Spinner().starts_with("\x89PNG"), true);
    if (auto to = std::getenv("SPINNER")) std::ofstream(to, std::ios::binary) << Draw::Spinner();
    Same("no such run", GetRun(server, 999999).status, 404);
    auto profile = GetProfile(server, score.playerId);
    Same("whose profile", profile.value ? profile.value->name : "", "Mod test");
    Same("their level", profile.value && profile.value->level >= 1 && profile.value->needed > 0, true);
    Same("no such player", GetProfile(server, 999999).error, "There is no such player.");
    Same("no picture yet", GetPicture(server, score.playerId, 1).status, 404);

    // Also without being linked
    Server const open{address, ""};
    auto seen = GetBoard(open, hash, "Standard", "Expert", 1, 10);
    Same("the leaderboard without a link", seen.value && !seen.value->scores.empty() && !seen.value->mine, true);
    Same("a play without a link", GetRun(open, score.id).value.has_value(), true);
    Same("its replay without a link", GetReplay(open, score.id).value.has_value(), true);
    Same("whose play it is without a link", GetProfile(open, score.playerId).value.has_value(), true);
    Same("attempts stay the player's own", GetAttempts(open, hash, "Standard", "Expert", 1, 10).status, 401);

    auto news = GetNews({address, ""});
    auto event = news.value ? std::find_if(news.value->begin(), news.value->end(), [](NewsItem const& n) { return n.id == "better-tech"; }) : std::vector<NewsItem>::iterator{};
    Same("the event is news", news.value && event != news.value->end() && event->title == "better tech" && event->ends > event->starts, true);
    Same("so are posts", news.value && std::any_of(news.value->begin(), news.value->end(), [](NewsItem const& n) { return !n.IsEvent() && n.at > 0; }), true);
    Same("posts are numbered", news.value && std::any_of(news.value->begin(), news.value->end(), [](NewsItem const& n) { return n.number == 1; }) && event->number == 0, true);
    auto drawn = GetEventPicture({address, ""}, "better-tech");
    Same("the event has its own picture", drawn.value && drawn.value->starts_with("\x89PNG"), true);
    Same("other events have none", GetEventPicture({address, ""}, "unknown").status, 404);
    Same("pictures only come from the server", GetPostPicture({address, ""}, "@example.com/a.png").error, "There is no picture.");
    Same("a shape for every post", Draw::PostShape(1).starts_with("\x89PNG") && Draw::PostShape(1) != Draw::PostShape(6) && Draw::PostShape(1000).starts_with("\x89PNG"), true);
    Stars stars{.pass = 2.1, .acc = 5.3, .tech = 3.2};
    Same("a triangle for a map", Draw::MapTriangle(stars).starts_with("\x89PNG") && Draw::MapTriangle(stars) != Draw::MapTriangle({}) && Draw::MapTriangle({.pass = 99, .acc = -1, .tech = 1e9}).starts_with("\x89PNG"), true);
    Same("different glyphs", Draw::Glyph("clan") != Draw::Glyph("runs") && Draw::Glyph("link") != Draw::Glyph("rim") && Draw::PrestigeShape(0) != Draw::PrestigeShape(7), true);
    for (auto icon : {"rattlesnake", "cobra", "penguin", "seal", "snail", "turtle", "rabbit", "cheetah", "camel", "linear", "bombs", "fitbeat"}) {
        auto meaning = Meaning({icon, "", ""});
        Same((std::string("a short meaning for ") + icon).c_str(), !meaning.empty() && std::count(meaning.begin(), meaning.end(), ' ') <= 2, true);
    }
    Same("the meaning of a cobra", Meaning({"cobra", "tech", "Tech"}), "Hard tech");
    Same("a sign of a newer server", Meaning({"owl", "tech", "Night"}), "Night");
    if (auto to = std::getenv("SHAPES")) {
        auto keep = [&](std::string const& name, std::string const& png) { std::ofstream(std::string(to) + "/" + name + ".png", std::ios::binary) << png; };
        for (auto name : {"disc", "rim", "clan", "runs", "link", "ask", "done", "rise", "fall", "lock", "chains"}) keep(name, Draw::Glyph(name));
        keep("triangle", Draw::MapTriangle(stars));
        for (int i : {0, 1, 2, 7}) keep("prestige" + std::to_string(i), Draw::PrestigeShape(i));
    }
    if (auto to = std::getenv("SHAPES")) for (int i = 1; i <= 12; i++) std::ofstream(std::string(to) + "/" + std::to_string(i) + "s.png", std::ios::binary) << Draw::PostShape(i);
    Same("no maps of it here", GetEventPlaylist({address, ""}, "better-tech").error, "This event has no maps yet.");
    Same("no such event", GetEventPlaylist({address, ""}, "a/b").error, "There is no such event.");

    auto board = GetBoard(server, hash, "Standard", "Expert", 1, 10);
    Same("on the board", board.value ? board.value->total : 0, 1);
    Same("mine", board.value && board.value->mine ? board.value->mine->id : 0, score.id);
    Same("none with modifiers here", GetBoard(server, hash, "Standard", "Expert", 1, 10, {"nomods", ""}).value->total, 0);
    Same("nor with pauses", GetBoard(server, hash, "Standard", "Expert", 1, 10, {"nopause", ""}).value->total, 0);
    Same("friends and me", GetBoard(server, hash, "Standard", "Expert", 1, 10, {"", "friends"}).value->total, 1);
    Same("no such kind", GetBoard(server, hash, "Standard", "Expert", 1, 10, {"golf", ""}).status, 400);
    Same("nobody holds it", board.value && !board.value->captor && board.value->mine->clans.empty(), true);
    Same("no such map", GetBoard(server, "nothash", "Standard", "Expert", 1, 10).status, 404);
    // The first player of a server may rank maps, others have to ask. Without BeatSaver's answer there is nothing to ask for
    auto asked = RequestRanking(server, hash);
    Same("a request is answered", !asked.value && !asked.error.empty() && (asked.status == 404 || asked.status == 503), true);
    Same("no request without a key", RequestRanking({address, "nope"}, hash).error, "This headset isn't linked.");
    Same("nobody asked yet", board.value ? board.value->request : "?", "");
    // This map isn't on BeatSaver, so it has no pp
    auto curve = GetPpCurve(server, hash, "Standard", "Expert", "DA,FS");
    Same("answer about the pp curve", curve.status, 200);
    Same("no pp curve for an unranked map", curve.value && curve.value->state != "ranked" && curve.value->pp.empty(), true);
    Same("no pp without a curve", PpCurve{}.At(0.9), 0.0);
    PpCurve made{"ranked", {0, 10, 30}};
    Same("pp between two steps", made.At(0.75), 20.0);
    Same("pp at and past the ends", made.At(-1) == 0 && made.At(0) == 0 && made.At(1) == 30 && made.At(2) == 30, true);
    auto coaching = GetCoaching(server, score.id);
    Same("coach finds something", coaching.value && !coaching.value->findings.empty(), true);

    TestStalled();
    TestUpdate(address, folder);

    if (failures) return std::cerr << failures << " checks failed\n", 1;
    std::cout << "All checks passed\n";
}
