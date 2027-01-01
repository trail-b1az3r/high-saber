#pragma once
// What the mod asks the server. Every call blocks: not for the main thread.
#include <array>
#include <cstdint>
#include <optional>
#include <string>
#include <vector>

namespace HighSaber {
    /// A server and the headset's key for it
    struct Server {
        std::string address, token;
        bool Linked() const { return !address.empty() && !token.empty(); }
    };

    /// "192.168.1.5" → "http://192.168.1.5:7490", "me.example.net" → "https://me.example.net". Empty when it is no address.
    std::string NormalizeAddress(std::string typed);

    /// Where a typed address may mean: a name on Tailscale is served over https by "tailscale serve", or is the PC itself.
    std::vector<std::string> Candidates(std::string const& typed);

    /// Asks the network for a HighSaber server. Empty when none answers.
    std::string Discover(int waitMs = 1500, int port = 7490);

    /// How a clan stands beside a name. The colour is always "#rrggbb"
    struct ClanTag { std::string tag, color; };

    /// How the player stood before a posted score and after it. Country ranks are 0 without a country
    struct Change {
        double ppBefore = 0, pp = 0;
        int rankBefore = 0, rank = 0, countryRankBefore = 0, countryRank = 0;
        std::string country;
    };
    /// Until an event is over, a run of it is only on the event's leaderboard. Rank: among the event's runs of the map, 0 when an earlier one of the player is better.
    /// Beats: it replaces the player's best when the event ends
    struct EventResult { std::string name; int rank = 0; bool beats = false; };

    struct Score {
        int64_t id = 0, playerId = 0, setAt = 0;
        std::string player, modifiers, headset, state;
        int rank = 0, baseScore = 0, misses = 0, badCuts = 0, bombs = 0, walls = 0, pauses = 0, maxCombo = 0;
        /// How many percent long pauses took off the score
        int pausePenalty = 0;
        double accuracy = 0, pp = 0, passPp = 0, accPp = 0, techPp = 0, staminaPp = 0, readingPp = 0;
        bool failed = false, fullCombo = false;
        /// How it stopped: failed, quit or restart, or lower for a clear that didn't beat the best. Empty for a clear that counts
        std::string ending;
        /// How much of the map was played, up to 1
        double reached = 1;
        /// When their profile picture was set. 0: they have none
        int64_t picture = 0;
        std::vector<ClanTag> clans;
        /// The hash, mode and difficulty it was played on, together and in small letters
        std::string map;
        /// Only in the answer to a posted score
        std::optional<Change> change;
        std::optional<EventResult> event;
    };

    /// One line of what a play did: the number now, and how much it moved. Way: 1 better, -1 worse, 0 the same
    struct Gain { std::string now, by; int way = 0; };
    /// PP, global rank and country rank, the last only for players with a country
    std::vector<Gain> GainsOf(Change const& change);
    /// What to say about a score that is on an event's leaderboard
    std::string EventNews(EventResult const& event);

    /// What a map asks for. Icon: the name of a picture in assets, without type_
    struct Sign { std::string icon, kind, name; };

    /// What a sign means, in three words at most
    std::string Meaning(Sign const& sign);

    struct Stars {
        double stars = 0, pass = 0, acc = 0, tech = 0;
        /// tech, speed, acc or stamina. Empty on servers that don't say it
        std::string type;
        /// The type first, then what else is special about the map
        std::vector<Sign> signs;
        /// Those the numbers are for, such as SF,DA. Empty for the map as it is
        std::string modifiers;
    };

    /// The clan with the most pp on a map
    struct Captor { std::string name; ClanTag tag; double pp = 0; };

    /// Which runs a leaderboard shows, as the server calls them
    struct BoardView {
        /// Empty for all, nomods, nopause, scpm or event
        std::string kind;
        /// Empty for everyone, friends or clan
        std::string scope;
    };

    struct Board {
        /// ranked, rated (stars without pp), unranked, unrated, pending or unrequested
        std::string state;
        Stars stars;
        /// The same with the modifiers that were asked for
        Stars played;
        /// open, approved or declined. Empty when nobody asked for this map to be ranked
        std::string request;
        bool requested = false;
        /// When a map that a rank admin declined can be asked for again. 0 for any other
        int64_t requestAgain = 0;
        /// The player got to the end of it without No Fail's help. Servers before 0.1.27 don't say
        bool passed = true;
        int total = 0, page = 1, pageSize = 10;
        std::vector<Score> scores;
        std::optional<Score> mine;
        std::optional<Captor> captor;
        /// The name of the event this map is in. Empty when it is in none that is on or about to begin
        std::string event;
        /// How much more pp a modifier gives on this map: 0.35 is 35% more
        std::vector<std::pair<std::string, double>> modifiers;
    };

    /// What is left of the pp of a run that No Fail saved
    inline constexpr double NoFailShare = 0.1;

    /// pp by accuracy for one map and modifiers, in even steps from 0% to 100%
    struct PpCurve {
        std::string state;
        std::vector<double> pp;
        /// With the modifiers. Servers before 0.1.32 don't say
        std::optional<Stars> rating;
        double At(double accuracy) const;
    };

    struct Player { int64_t id = 0; std::string name; double pp = 0; int rank = 0; int64_t picture = 0; };

    /// What the website calls its pp formula
    constexpr char const* PpName = "PPv1.2";

    /// The arms of the pentagram, clockwise from the top, with the website's colours
    constexpr std::array<char const*, 5> SkillNames{"Accuracy", "Pass", "Stamina", "Reading", "Tech"};
    constexpr std::array<std::array<float, 3>, 5> SkillColors{{{1, 0.302f, 1}, {0.549f, 1, 1}, {1, 0.706f, 0.329f}, {0.435f, 0.89f, 0.604f}, {1, 0.361f, 0.541f}}};

    struct Skill { double pp = 0, share = 0; };
    struct Profile : Player {
        std::array<Skill, 5> skills;
        int prestige = 0, level = 1, into = 0, needed = 0;
    };

    struct Mistake { double time = 0; /** miss, bad or bomb */ std::string kind; };
    /// What one hand did in a run
    struct HandStats {
        /// Average points before the cut, for the centre and after it
        std::array<double, 3> cut{};
        /// Swing before and after the cut, 1 is a full one
        double before = 0, after = 0, timeDependence = 0;
        /// How far from the beat, in seconds
        double timing = 0;
        int misses = 0, badCuts = 0, bombs = 0;
    };
    struct RunStats {
        HandStats left, right;
        /// Average cut for each place, from the bottom left. 0 where no notes were
        std::array<double, 12> grid{};
        /// The most cuts of 115 in a row
        int streak = 0;
        double fcAccuracy = 0, jumpDistance = 0, height = 0, pausedSeconds = 0;
        std::array<double, 3> head{};
    };
    /// What the server read from the replay of a score
    struct PlayedRun {
        bool replay = false;
        /// The accuracy so far, for every second
        std::vector<double> graph;
        std::vector<Mistake> mistakes;
        /// The average score of a hand's cuts, out of 115. 0 without any
        double left = 0, right = 0;
        /// Only with a replay
        std::optional<RunStats> stats;
        /// pp without mistakes, and what modifiers added: 0.35 is 35%
        double fcPp = 0, bonus = 0;
        int watched = 0;
        std::vector<ClanTag> clans;
        /// Whether the player of this headset follows them. Empty for their own runs
        std::optional<bool> isFriend;
    };

    struct Finding { std::string title, detail, advice; std::optional<double> time; };
    struct Coaching { std::string advice; std::vector<Finding> findings; };

    template <class T>
    struct Answer {
        std::optional<T> value;
        /// Why there is no value, for the player to read
        std::string error;
        long status = 0;
    };

    /// An event or a post in the news. Times are unix seconds, 0 for none
    struct NewsItem {
        /// The event's name in addresses. Empty for a post
        std::string id, title, text;
        int64_t at = 0, starts = 0, ends = 0;
        int maps = 0;
        /// Which post it is, from 1 for the first there ever was. 0 for events, and from older servers
        int number = 0;
        /// The address of the picture somebody chose for a post, on the server. Empty for its shape
        std::string picture;
        bool IsEvent() const { return !id.empty(); }
    };

    struct LinkCode { std::string code, poll; };
    struct LinkState { bool linked = false; std::string token, name; };

    bool IsHighSaber(std::string const& address);
    Answer<LinkCode> StartLink(std::string const& address);
    Answer<LinkState> PollLink(std::string const& address, std::string const& poll);
    /// With the secret from the player's page on the website, however it was typed
    Answer<LinkState> LinkWithSecret(std::string const& address, std::string const& secret);
    Answer<Player> GetMe(Server const& server);
    Answer<Profile> GetProfile(Server const& server, int64_t player);
    /// A PNG or JPEG
    Answer<std::string> GetPicture(Server const& server, int64_t player, int64_t version);
    Answer<PlayedRun> GetRun(Server const& server, int64_t score);
    Answer<Board> GetBoard(Server const& server, std::string const& hash, std::string const& mode, std::string const& difficulty, int page, int count, BoardView const& view = {}, std::string const& modifiers = "");
    /// Every run of the player on this map, the latest first. Nobody else gets to see the failed ones.
    Answer<Board> GetAttempts(Server const& server, std::string const& hash, std::string const& mode, std::string const& difficulty, int page, int count);
    Answer<PpCurve> GetPpCurve(Server const& server, std::string const& hash, std::string const& mode, std::string const& difficulty, std::string const& modifiers);
    /// Asks for the map to be ranked. Gives how many players want that.
    Answer<int> RequestRanking(Server const& server, std::string const& hash);
    /// The map's stars as they are with these modifiers. The same ones when the server doesn't say
    Stars StarsWith(Server const& server, std::string const& hash, std::string const& mode, std::string const& difficulty, std::string const& modifiers, Stars const& plain);
    /// Whether a finished run beats the player's best on its map, and what that is worth
    struct Worth { bool send = true; double pp = 0, accuracy = 0; bool all = false; };
    /// all: the server keeps every run of this player whole, also the attempts. `bsrp` says in its INFO section what was played. No value when it doesn't, or the server can't tell
    Answer<Worth> GetWorth(Server const& server, std::string const& bsrp);
    Answer<Score> SendScore(Server const& server, std::string const& bsrp);
    /// A run that was failed, quit or restarted, as a BSOR or BSRP. `ending` as in Score
    Answer<Score> SendAttempt(Server const& server, std::string const& file, std::string const& ending);
    /// Adds or removes a friend. Gives whether they are one now
    Answer<bool> SetFriend(Server const& server, int64_t player, bool on);
    Answer<std::string> GetReplay(Server const& server, int64_t score);
    /// The headset doesn't have to be linked for these two
    Answer<std::vector<NewsItem>> GetNews(Server const& server);
    /// The PNG at the address in a post
    Answer<std::string> GetPostPicture(Server const& server, std::string const& picture);
    /// The covers of its hardest maps in one PNG
    Answer<std::string> GetEventPicture(Server const& server, std::string const& event);
    /// The event's maps as a .bplist, checked to have songs in it
    Answer<std::string> GetEventPlaylist(Server const& server, std::string const& event);
    Answer<Coaching> GetCoaching(Server const& server, int64_t score);
}
