#pragma once
#include <functional>
#include <string>

#include "core/client.hpp"

/// Downloads an event's playlist and the maps in it, and puts both into the game. For the main thread
namespace HighSaber::EventMaps {
    /// One at a time; does nothing while another is going on
    void Start(NewsItem const& event);
    bool Busy();
    /// How far this event is, or how it went. Empty when it wasn't asked for
    std::string Said(std::string const& event);
    /// Called on every step
    void OnChange(std::function<void()> callback);
    void Install();
}
