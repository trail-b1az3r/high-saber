#pragma once
#include "config-utils/shared/config-utils.hpp"

/// Where the mod links to unless the player types something else. Empty: it looks for a PC on the Wi-Fi.
inline constexpr char const* DefaultAddress = "https://highsaber.ing";
/// Where the same server was before. Headsets linked there move over by themselves.
inline constexpr char const* FormerAddress = "https://pep-wobbly-vivacious.ngrok-free.dev";

/// Instead of a preset's name. Empty: what the saber mod's settings say
inline constexpr char const* SabersOff = "-";

DECLARE_CONFIG(Config) {
    CONFIG_VALUE(Address, std::string, "Server address", "");
    CONFIG_VALUE(Found, bool, "Address was found on the network", true);
    CONFIG_VALUE(Token, std::string, "Headset key", "");
    CONFIG_VALUE(Name, std::string, "Player name", "");
    CONFIG_VALUE(Sabers, std::string, "ReeSabers preset in replays", "");
    CONFIG_VALUE(ShowPanel, bool, "Show the HighSaber leaderboard", true);
    CONFIG_VALUE(Updates, bool, "Update by itself", true);
    CONFIG_VALUE(Submit, bool, "Send scores", true);
};
