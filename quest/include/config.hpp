#pragma once
#include "config-utils/shared/config-utils.hpp"

DECLARE_CONFIG(Config) {
    CONFIG_VALUE(Address, std::string, "Server address", "");
    CONFIG_VALUE(Found, bool, "Address was found on the network", true);
    CONFIG_VALUE(Token, std::string, "Headset key", "");
    CONFIG_VALUE(Name, std::string, "Player name", "");
    CONFIG_VALUE(ShowPanel, bool, "Show the HighSaber leaderboard", true);
};
