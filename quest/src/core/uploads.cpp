#include "core/uploads.hpp"
#include "core/background.hpp"
#include "core/bsrp.hpp"

#include <algorithm>
#include <chrono>
#include <fstream>

namespace fs = std::filesystem;

namespace HighSaber {
    // Refused recordings are kept for a while, in case the server was wrong
    static constexpr size_t KeptRefused = 20;
    /// Without a server, attempts would fill the headset
    static constexpr size_t KeptAttempts = 50;

    static std::vector<fs::path> Files(fs::path const& folder) {
        std::vector<fs::path> files;
        std::error_code error;
        for (auto& entry : fs::directory_iterator(folder, error))
            if (entry.path().extension() == ".bsrp" || entry.path().extension() == ".bsor") files.push_back(entry.path());
        std::sort(files.begin(), files.end());
        return files;
    }

    /// How an attempt ended, or nothing for a clear: 1700000000000-3-quit.bsrp. Versions before 0.1.37 stored attempts as .bsor
    static std::string EndingOf(fs::path const& file) {
        auto stem = file.stem().string();
        auto last = stem.substr(stem.rfind('-') + 1);
        return last.empty() || (last[0] >= '0' && last[0] <= '9') ? "" : last;
    }

    Uploads::Uploads(fs::path folder, std::function<Server()> server, std::function<void(State const&)> changed)
        : folder(std::move(folder)), server(std::move(server)), changed(std::move(changed)) {
        std::error_code error;
        fs::create_directories(this->folder / "refused", error);
    }

    std::vector<fs::path> Uploads::Pending() const { return Files(folder); }

    bool Uploads::Store(std::string const& bytes, std::string const& ending) {
        auto now = std::chrono::duration_cast<std::chrono::milliseconds>(std::chrono::system_clock::now().time_since_epoch()).count();
        std::string name;
        {
            std::lock_guard lock(mutex);
            name = std::to_string(now) + "-" + std::to_string(counter++) + ending;
        }
        auto half = folder / (name + ".part");
        std::error_code error;
        {
            std::ofstream file(half, std::ios::binary);
            file.write(bytes.data(), static_cast<std::streamsize>(bytes.size()));
            file.close();
            if (!file) {
                fs::remove(half, error);
                return false;
            }
        }
        fs::rename(half, folder / (name + ".bsrp"), error);
        if (error) return false;
        auto waiting = Pending();
        std::erase_if(waiting, [](fs::path const& path) { return EndingOf(path).empty(); });
        for (size_t old = 0; old + KeptAttempts < waiting.size(); old++) fs::remove(waiting[old], error);
        Wake();
        return true;
    }

    void Uploads::Wake() {
        { std::lock_guard lock(mutex); woken = true; }
        wake.notify_one();
    }

    int Uploads::SendAll() {
        auto files = Pending();
        for (size_t i = 0; i < files.size(); i++) {
            int left = static_cast<int>(files.size() - i);
            auto to = server();
            if (!to.Linked()) {
                changed({State::Waiting, left, "Link this headset to post your scores.", {}});
                return left;
            }
            auto ending = EndingOf(files[i]);
            bool attempt = !ending.empty();
            std::error_code sized;
            std::ifstream file(files[i], std::ios::binary);
            auto size = fs::file_size(files[i], sized);
            std::string bytes(sized ? 0 : size, '\0');
            if (!file.read(bytes.data(), static_cast<std::streamsize>(bytes.size()))) bytes.clear();
            file.close();
            changed({State::Sending, left, attempt ? "Saving your attempt" : "Posting your score", {}, attempt});
            if (!attempt) {
                if (auto worth = GetWorth(to, bytes); worth.value && !worth.value->send) {
                    std::error_code error;
                    fs::remove(files[i], error);
                    changed({State::Lower, left - 1, "", {}, false, *worth.value});
                    continue;
                }
            }
            // Only of some players the server keeps more of an attempt than the recording
            if (attempt && files[i].extension() == ".bsrp")
                if (auto worth = GetWorth(to, bytes); !worth.value || !worth.value->all)
                    if (auto bsor = ReadSection(bytes, "BSOR"); !bsor.empty()) bytes = std::move(bsor);
            auto answer = attempt ? SendAttempt(to, bytes, ending) : SendScore(to, bytes);
            std::error_code error;
            if (answer.value) {
                fs::remove(files[i], error);
                changed({State::Sent, left - 1, "", answer.value, attempt});
            } else if (attempt && answer.status == 404) {
                // A server from before attempts
                fs::remove(files[i], error);
                changed({State::Idle, left - 1, "", {}, attempt});
            } else if (answer.status == 400 || answer.status == 413) {
                fs::rename(files[i], folder / "refused" / files[i].filename(), error);
                if (error) fs::remove(files[i], error);
                auto refused = Files(folder / "refused");
                for (size_t old = 0; old + KeptRefused < refused.size(); old++) fs::remove(refused[old], error);
                changed({State::Refused, left - 1, answer.error, {}, attempt});
            } else {
                changed({State::Waiting, left, answer.status == 401 ? "This headset is no longer linked. Link it again to post your scores." : answer.error + (attempt ? " Your attempt is kept and will be sent later." : " Your score is saved and will be posted later."), {}, attempt});
                return left;
            }
        }
        return 0;
    }

    void Uploads::Start() {
        InBackground([this] {
            int pause = 0;
            while (true) {
                int left = SendAll();
                pause = left == 0 ? 0 : std::min(300, std::max(15, pause * 2));
                std::unique_lock lock(mutex);
                if (left == 0) wake.wait(lock, [this] { return woken; });
                else wake.wait_for(lock, std::chrono::seconds(pause), [this] { return woken; });
                if (woken) pause = 0;
                woken = false;
            }
        });
    }
}
