#include "livepp.hpp"

#include "GlobalNamespace/GameplayModifiers.hpp"
#include "app.hpp"
#include "bsml/shared/BSML/MainThreadScheduler.hpp"
#include "conditional-dependencies/shared/main.hpp"
#include "metacore/shared/events.hpp"
#include "metacore/shared/internals.hpp"
#include "recorder.hpp"
#include "ui/format.hpp"

namespace HighSaber::LivePp {
    enum State { None, Loading, Ranked };
    static State state = None;
    static PpCurve curve;
    /// The map and modifiers the curve is for
    static std::string loaded;
    /// Tells answers for a run left meanwhile apart
    static int asked;
    static std::vector<void (*)()> listeners;

    static void Set(State now) {
        state = now;
        for (auto listener : listeners) listener();
    }

    static void Load(int ask, std::function<Answer<PpCurve>()> const& get, int tries) {
        App::Async<Answer<PpCurve>>(get, [=](Answer<PpCurve>& answer) {
            if (ask != asked) return;
            // A map nobody has looked at is rated first
            if (answer.value ? answer.value->state == "pending" && tries < 60 : answer.status == 0 && tries < 3) {
                BSML::MainThreadScheduler::ScheduleAfterTime(2, [=] { if (ask == asked) Load(ask, get, tries + 1); });
                return;
            }
            bool ranked = answer.value && answer.value->state == "ranked" && !answer.value->pp.empty();
            if (ranked) curve = std::move(*answer.value);
            else loaded.clear();
            Set(ranked ? Ranked : None);
        });
    }

    static void Started() {
        int ask = ++asked;
        auto key = MetaCore::Internals::beatmapKey;
        auto server = App::CurrentServer();
        auto hash = key.IsValid() ? MapHash(key) : "";
        if (hash.empty() || !server.Linked()) {
            loaded.clear();
            return Set(None);
        }
        auto mode = ModeName(key), difficulty = DifficultyName(key.difficulty);
        auto modifiers = MetaCore::Internals::modifiers ? Recorder::Modifiers(MetaCore::Internals::modifiers, 1) : "";
        auto wanted = server.address + "/" + hash + "/" + mode + "/" + difficulty + "/" + modifiers;
        // The same run again
        if (std::exchange(loaded, wanted) == wanted && state == Ranked) return Set(Ranked);
        Set(Loading);
        Load(ask, [=] { return GetPpCurve(server, hash, mode, difficulty, modifiers); }, 0);
    }

    void Install() { MetaCore::Events::AddCallback(MetaCore::Events::GameplaySceneStarted, Started); }
}

EXPOSE_API(HighSaberMapState, int) { return HighSaber::LivePp::state; }
EXPOSE_API(HighSaberPp, float, float accuracy, bool failed) {
    if (HighSaber::LivePp::state != HighSaber::LivePp::Ranked) return 0;
    // No Fail saved the run, or it would be over
    return static_cast<float>(HighSaber::LivePp::curve.At(accuracy) * (failed ? HighSaber::NoFailShare : 1));
}
EXPOSE_API(HighSaberOnPpChange, void, void (*changed)()) { HighSaber::LivePp::listeners.push_back(changed); }
