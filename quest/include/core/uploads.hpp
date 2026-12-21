#pragma once
#include <condition_variable>
#include <filesystem>
#include <functional>
#include <mutex>
#include <string>

#include "core/client.hpp"

namespace HighSaber {
    /// Recordings wait on disk until the server has them, so none is lost when the PC is off.
    class Uploads {
       public:
        struct State {
            enum Kind { Idle, Sending, Sent, Refused, Waiting } kind = Idle;
            /// How many recordings still wait
            int left = 0;
            std::string message;
            std::optional<Score> score;
        };

        /// `server` is asked before each try; `changed` is called on the worker's thread.
        Uploads(std::filesystem::path folder, std::function<Server()> server, std::function<void(State const&)> changed);
        /// Stores a recording and sends it. Returns false when it could not be stored.
        bool Add(std::string const& bsrp);
        /// Tries again now, for when the headset was just linked
        void Wake();
        /// Starts the worker. It runs until the game closes.
        void Start();
        /// Sends what waits, once. Returns how many are left.
        int SendAll();

       private:
        std::vector<std::filesystem::path> Pending() const;
        std::filesystem::path folder;
        std::function<Server()> server;
        std::function<void(State const&)> changed;
        std::mutex mutex;
        std::condition_variable wake;
        bool woken = false;
        int counter = 0;
    };
}
