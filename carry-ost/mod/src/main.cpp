// Carried Packs: shows built-in music packs carried over from a newer Beat Saber (OST 8 and OST 9) in OST and Extras, each right
// after the pack before it (OST 7), as they are in the newer game.
//
// carry-ost/carry_ost.py makes them SongCore levels in CustomLevels/Carried packs/<pack>/<nn level>, with packs.json beside them,
// which Mods Before Sunday puts there when it mods 1.40.8. SongCore loads them like any custom level; this takes them out of
// Custom Levels and gives each pack its own place.
#include <algorithm>
#include <filesystem>
#include <fstream>
#include <map>
#include <sstream>
#include <string>
#include <vector>

#include "beatsaber-hook/shared/config/rapidjson-utils.hpp"
#include "beatsaber-hook/shared/utils/hooking.hpp"
#include "beatsaber-hook/shared/utils/il2cpp-functions.hpp"
#include "beatsaber-hook/shared/utils/logging.hpp"
#include "scotland2/shared/modloader.h"

#include "GlobalNamespace/BeatmapLevel.hpp"
#include "GlobalNamespace/BeatmapLevelPack.hpp"
#include "GlobalNamespace/BeatmapLevelsModel.hpp"
#include "GlobalNamespace/BeatmapLevelsRepository.hpp"
#include "System/Collections/Generic/List_1.hpp"
#include "UnityEngine/ImageConversion.hpp"
#include "UnityEngine/Rect.hpp"
#include "UnityEngine/Sprite.hpp"
#include "UnityEngine/Texture2D.hpp"
#include "UnityEngine/Vector2.hpp"

#include "songcore/shared/SongCore.hpp"
#include "songcore/shared/SongLoader/CustomBeatmapLevel.hpp"
#include "songcore/shared/SongLoader/CustomBeatmapLevelsRepository.hpp"
#include "songcore/shared/SongLoader/CustomLevelPack.hpp"

static constexpr auto logger = Paper::ConstLoggerContext(MOD_ID);
static modloader::ModInfo modInfo = {MOD_ID, VERSION, 0};

using namespace GlobalNamespace;
using SongCore::SongLoader::CustomBeatmapLevel;
using SongCore::SongLoader::CustomBeatmapLevelsRepository;
using SongCore::SongLoader::CustomLevelPack;

namespace CarriedPacks {
    static constexpr std::string_view folderName = "Carried packs";

    struct Carried {
        std::string id;         // its ID in the newer game, such as OstVol8
        std::string carriedId;  // starts with custom_levelPack_, so SongCore says it's owned
        std::string name;
        std::string shortName;
        std::string folder;
        std::string cover;
        std::string after;  // the pack it comes right after: OST 7's ID, or another carried pack's `id`
        SafePtr<CustomLevelPack> pack;
    };

    static std::vector<Carried> carried;
    static bool read = false;
    static BeatmapLevelsModel* levelsModel = nullptr;

    static std::filesystem::path Root() {
        auto preferred = SongCore::API::Loading::GetPreferredCustomLevelPath();
        if (preferred.empty()) preferred = "/sdcard/ModData/com.beatgames.beatsaber/Mods/SongCore/CustomLevels";
        return preferred / folderName;
    }

    static std::string String(rapidjson::Value const& object, char const* key) {
        auto member = object.FindMember(key);
        return member != object.MemberEnd() && member->value.IsString() ? member->value.GetString() : "";
    }

    static void Read() {
        if (read) return;
        read = true;
        auto path = Root() / "packs.json";
        std::ifstream file(path);
        if (!file) {
            logger.info("No {}, so no packs to carry", path.string());
            return;
        }
        std::stringstream text;
        text << file.rdbuf();
        rapidjson::Document document;
        document.Parse(text.str().c_str());
        if (document.HasParseError() || !document.IsObject() || !document.HasMember("packs") || !document["packs"].IsArray()) {
            logger.error("{} can't be read", path.string());
            return;
        }
        for (auto const& entry : document["packs"].GetArray()) {
            if (!entry.IsObject()) continue;
            Carried pack;
            pack.id = String(entry, "id");
            pack.carriedId = String(entry, "carriedID");
            pack.name = String(entry, "name");
            pack.shortName = String(entry, "shortName");
            pack.folder = String(entry, "folder");
            pack.cover = String(entry, "cover");
            pack.after = String(entry, "after");
            if (pack.carriedId.rfind("custom_levelPack_", 0) != 0) pack.carriedId = "custom_levelPack_HighSaber_" + pack.id;
            if (pack.folder.empty() || pack.folder.find('/') != std::string::npos) continue;
            carried.push_back(std::move(pack));
        }
        logger.info("{} packs to carry", carried.size());
    }

    static UnityEngine::Sprite* LoadSprite(std::filesystem::path const& path) {
        std::ifstream file(path, std::ios::binary);
        if (!file) return nullptr;
        std::vector<uint8_t> bytes((std::istreambuf_iterator<char>(file)), std::istreambuf_iterator<char>());
        if (bytes.empty()) return nullptr;
        ArrayW<uint8_t> data(bytes.size());
        std::copy(bytes.begin(), bytes.end(), data.begin());
        auto texture = UnityEngine::Texture2D::New_ctor(2, 2);
        if (!UnityEngine::ImageConversion::LoadImage(texture, data, false)) return nullptr;
        auto rect = UnityEngine::Rect(0, 0, texture->get_width(), texture->get_height());
        return UnityEngine::Sprite::Create(texture, rect, UnityEngine::Vector2(0.5f, 0.5f), 100.0f);
    }

    static CustomLevelPack* PackOf(Carried& pack) {
        if (!pack.pack.isHandleValid()) {
            UnityEngine::Sprite* cover = pack.cover.empty() ? nullptr : LoadSprite(Root() / pack.folder / pack.cover);
            auto made = CustomLevelPack::New(pack.carriedId, pack.name.empty() ? pack.shortName : pack.name, cover);
            if (!pack.shortName.empty()) made->shortPackName = pack.shortName;
            if (cover) made->smallCoverImage = cover;
            pack.pack.emplace(made);
        }
        return pack.pack.ptr();
    }

    /// The pack folder a level is in, if it is in one of ours.
    static std::string FolderOf(CustomBeatmapLevel* level) {
        std::string path(level->customLevelPath);
        auto marker = "/" + std::string(folderName) + "/";
        auto at = path.find(marker);
        if (at == std::string::npos) return "";
        auto rest = path.substr(at + marker.size());
        return rest.substr(0, rest.find('/'));
    }

    /// Ours, in the order of their folders (01, 02, ...), out of Custom Levels.
    static void FillPacks() {
        Read();
        if (carried.empty()) return;
        std::map<std::string, std::vector<std::pair<std::string, CustomBeatmapLevel*>>> byFolder;
        for (auto level : SongCore::API::Loading::GetAllLevels()) {
            auto folder = FolderOf(level);
            if (!folder.empty()) byFolder[folder].emplace_back(std::string(level->customLevelPath), level);
        }
        for (auto& pack : carried) {
            auto& levels = byFolder[pack.folder];
            std::sort(levels.begin(), levels.end(), [](auto const& a, auto const& b) { return a.first < b.first; });
            std::vector<CustomBeatmapLevel*> ordered;
            for (auto& [_, level] : levels) ordered.push_back(level);
            PackOf(pack)->SetLevels(std::span<CustomBeatmapLevel* const>(ordered));
            logger.info("{}: {} levels", pack.shortName, ordered.size());
        }

        if (auto custom = SongCore::API::Loading::GetCustomLevelPack()) {
            std::vector<BeatmapLevel*> kept;
            for (auto level : custom->_beatmapLevels) {
                auto customLevel = il2cpp_utils::try_cast<CustomBeatmapLevel>(level).value_or(nullptr);
                if (!customLevel || FolderOf(customLevel).empty()) kept.push_back(level);
            }
            custom->SetLevels(std::span<BeatmapLevel* const>(kept));
        }

        // In the repository of every pack, so the game finds them by ID. SongCore fixes its dictionaries right after this.
        if (levelsModel) {
            auto all = il2cpp_utils::try_cast<CustomBeatmapLevelsRepository>(levelsModel->_allLoadedBeatmapLevelsRepository).value_or(nullptr);
            if (all) {
                for (auto& pack : carried) {
                    all->RemoveLevelPack(PackOf(pack));
                    all->AddLevelPack(PackOf(pack));
                }
            }
        }
    }

    static bool IsOst(BeatmapLevelPack* pack) {
        std::string id(pack->packID);
        std::transform(id.begin(), id.end(), id.begin(), ::tolower);
        return id.rfind("ostvol", 0) == 0;
    }

    /// OST and Extras, with each carried pack after the one it follows.
    static void PlacePacks(BeatmapLevelsModel* self) {
        Read();
        auto ost = self->ostAndExtrasBeatmapLevelsRepository;
        if (carried.empty() || !ost) return;

        std::vector<BeatmapLevelPack*> packs;
        auto existing = ost->_beatmapLevelPacks;
        for (int i = 0; i < existing->get_Length(); i++) {
            auto pack = existing[i];
            bool ours = std::any_of(carried.begin(), carried.end(), [&](auto& c) { return std::string(pack->packID) == c.carriedId; });
            if (!ours) packs.push_back(pack);
        }
        for (auto& pack : carried) {
            auto made = PackOf(pack);
            if (packs.empty()) {
                packs.push_back(made);
                continue;
            }
            auto after = std::find_if(packs.begin(), packs.end(), [&](BeatmapLevelPack* p) {
                std::string id(p->packID);
                if (id == pack.after) return true;
                return std::any_of(carried.begin(), carried.end(), [&](auto& c) { return c.id == pack.after && c.carriedId == id; });
            });
            if (after == packs.end()) {  // after the last OST, or at the end
                auto lastOst = std::find_if(packs.rbegin(), packs.rend(), IsOst);
                after = lastOst == packs.rend() ? packs.end() - 1 : (lastOst + 1).base();
            }
            packs.insert(after + 1, made);
        }

        auto repository = CustomBeatmapLevelsRepository::New_ctor();
        for (auto pack : packs) repository->AddLevelPack(pack);
        repository->FixBackingDictionaries();
        self->ostAndExtrasBeatmapLevelsRepository = repository;
        logger.info("OST and Extras has {} packs", packs.size());
    }

    MAKE_HOOK_MATCH(LoadAllBeatmapLevelPacks, &BeatmapLevelsModel::LoadAllBeatmapLevelPacks, void, BeatmapLevelsModel* self) {
        LoadAllBeatmapLevelPacks(self);
        levelsModel = self;
        PlacePacks(self);
    }

    void Install() {
        INSTALL_HOOK(logger, LoadAllBeatmapLevelPacks);
        SongCore::API::Loading::GetCustomLevelPacksWillRefreshEvent() += [](CustomBeatmapLevelsRepository*) { FillPacks(); };
    }
}

extern "C" __attribute__((visibility("default"))) void setup(CModInfo* info) noexcept {
    *info = modInfo.to_c();
    Paper::Logger::RegisterFileContextId(MOD_ID);
}

extern "C" __attribute__((visibility("default"))) void late_load() noexcept {
    il2cpp_functions::Init();
    CarriedPacks::Install();
}
