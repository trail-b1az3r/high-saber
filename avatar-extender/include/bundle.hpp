#pragma once
// Reads Unity asset bundles by the type trees they bring: enough for the objects and scripts of an avatar. Pictures and meshes are passed over.
#include <cstdint>
#include <filesystem>
#include <map>
#include <string>
#include <utility>
#include <vector>

namespace AvatarExtender {
    /// Anything a type tree describes. What isn't there reads as nothing: 0, "" or an empty list.
    struct Value {
        double number = 0;
        int64_t whole = 0;
        std::string text;
        std::vector<std::pair<std::string, Value>> fields;
        std::vector<Value> items;

        Value const& operator[](char const* name) const;
        bool Has(char const* name) const;
        float Real(float otherwise = 0) const { return known ? static_cast<float>(number) : otherwise; }
        bool known = false;
    };

    struct Object { int32_t kind; Value value; };

    /// The objects of the kinds asked for (Unity's class numbers), by their number. Throws std::runtime_error when the file isn't a bundle or is damaged.
    std::map<int64_t, Object> ReadBundle(std::filesystem::path const& file, std::vector<int32_t> const& kinds);

    std::vector<uint8_t> UnpackLz4(uint8_t const* from, size_t packed, size_t size);
    std::vector<uint8_t> UnpackLzma(uint8_t const* from, size_t packed, size_t size);
}
