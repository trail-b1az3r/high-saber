#pragma once

/// What a run is worth so far, for counter mods. They find these with conditional-dependencies in "highsaber":
///   int  HighSaberMapState()                 0: not ranked or not linked, 1: loading, 2: ranked
///   float HighSaberPp(float accuracy, bool failed)   `failed`: No Fail saved the run, which leaves a tenth
///   void HighSaberOnPpChange(void (*)())     called when the state changes; stays registered
/// All of them are for the main thread.
namespace HighSaber::LivePp {
    void Install();
}
