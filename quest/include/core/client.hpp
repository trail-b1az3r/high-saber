#pragma once
// What the mod asks the server. Every call blocks: not for the main thread.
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

    struct Score {
        int64_t id = 0, playerId = 0, setAt = 0;
        std::string player, modifiers, headset, state;
        int rank = 0, baseScore = 0, misses = 0, badCuts = 0, bombs = 0, walls = 0, pauses = 0, maxCombo = 0;
        double accuracy = 0, pp = 0, passPp = 0, accPp = 0, techPp = 0, staminaPp = 0, lengthPp = 0;
        bool failed = false, fullCombo = false;
    };

    struct Stars { double stars = 0, pass = 0, acc = 0, tech = 0; };

    struct Board {
        /// ranked, unranked, pending or unrequested
        std::string state;
        Stars stars;
        /// open, approved or declined. Empty when nobody asked for this map to be ranked
        std::string request;
        int requests = 0;
        bool requested = false;
        int total = 0, page = 1, pageSize = 10;
        std::vector<Score> scores;
        std::optional<Score> mine;
    };

    /// pp by accuracy for one map and modifiers, in even steps from 0% to 100%
    struct PpCurve {
        std::string state;
        std::vector<double> pp;
        double At(double accuracy) const;
    };

    struct Player { int64_t id = 0; std::string name; double pp = 0; int rank = 0; };

    struct Finding { std::string title, detail, advice; std::optional<double> time; };
    struct Coaching { std::string advice; std::vector<Finding> findings; };

    template <class T>
    struct Answer {
        std::optional<T> value;
        /// Why there is no value, for the player to read
        std::string error;
        long status = 0;
    };

    struct LinkCode { std::string code, poll; };
    struct LinkState { bool linked = false; std::string token, name; };

    bool IsHighSaber(std::string const& address);
    Answer<LinkCode> StartLink(std::string const& address);
    Answer<LinkState> PollLink(std::string const& address, std::string const& poll);
    /// With the secret from the player's page on the website, however it was typed
    Answer<LinkState> LinkWithSecret(std::string const& address, std::string const& secret);
    Answer<Player> GetMe(Server const& server);
    Answer<Board> GetBoard(Server const& server, std::string const& hash, std::string const& mode, std::string const& difficulty, int page, int count);
    Answer<PpCurve> GetPpCurve(Server const& server, std::string const& hash, std::string const& mode, std::string const& difficulty, std::string const& modifiers);
    /// Asks for the map to be ranked. Gives how many players want that.
    Answer<int> RequestRanking(Server const& server, std::string const& hash);
    Answer<Score> SendScore(Server const& server, std::string const& bsrp);
    Answer<std::string> GetReplay(Server const& server, int64_t score);
    Answer<Coaching> GetCoaching(Server const& server, int64_t score);
}
