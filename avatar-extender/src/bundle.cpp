#include "bundle.hpp"

#include <algorithm>
#include <bit>
#include <cstring>
#include <fstream>
#include <stdexcept>

namespace fs = std::filesystem;

namespace AvatarExtender {
    [[noreturn]] static void Damaged() { throw std::runtime_error("the bundle is damaged"); }

    static Value const nothing;
    Value const& Value::operator[](char const* name) const {
        for (auto const& [field, value] : fields) if (field == name) return value;
        return nothing;
    }
    bool Value::Has(char const* name) const { return &(*this)[name] != &nothing; }

    /// Names a type tree refers to by their place in Unity's own list
    static std::string Common(uint32_t offset) {
        static std::string const all =
        "AABB|AnimationClip|AnimationCurve|AnimationState|Array|Base|BitField|bitset|bool|char|ColorRGBA|Component|data|deque|double|dynamic_array|FastProperty"
        "Name|first|float|Font|GameObject|Generic Mono|GradientNEW|GUID|GUIStyle|int|list|long long|map|Matrix4x4f|MdFour|MonoBehaviour|MonoScript|m_ByteSize|m"
        "_Curve|m_EditorClassIdentifier|m_EditorHideFlags|m_Enabled|m_ExtensionPtr|m_GameObject|m_Index|m_IsArray|m_IsStatic|m_MetaFlag|m_Name|m_ObjectHideFlag"
        "s|m_PrefabInternal|m_PrefabParentObject|m_Script|m_StaticEditorFlags|m_Type|m_Version|Object|pair|PPtr<Component>|PPtr<GameObject>|PPtr<Material>|PPtr"
        "<MonoBehaviour>|PPtr<MonoScript>|PPtr<Object>|PPtr<Prefab>|PPtr<Sprite>|PPtr<TextAsset>|PPtr<Texture>|PPtr<Texture2D>|PPtr<Transform>|Prefab|Quaternio"
        "nf|Rectf|RectInt|RectOffset|second|set|short|size|SInt16|SInt32|SInt64|SInt8|staticvector|string|TextAsset|TextMesh|Texture|Texture2D|Transform|Typele"
        "ssData|UInt16|UInt32|UInt64|UInt8|unsigned int|unsigned long long|unsigned short|vector|Vector2f|Vector3f|Vector4f|m_ScriptingClassIdentifier|Gradient"
        "|Type*|int2_storage|int3_storage|BoundsInt|m_CorrespondingSourceObject|m_PrefabInstance|m_PrefabAsset|FileSize|Hash128|RenderingLayerMask|fixed_array|"
        "EntityId|LoadableObjectId|LoadableSceneId";
        if (offset >= all.size()) return "";
        return all.substr(offset, all.find('|', offset) - offset);
    }

    namespace {
        struct Bytes {
            uint8_t const* data; size_t size, at = 0; bool big = false;
            uint8_t const* Take(uint64_t count) { if (count > size - at) Damaged(); auto const* here = data + at; at += count; return here; }
            template <typename T> T Get() {
                uint8_t copy[sizeof(T)];
                std::memcpy(copy, Take(sizeof(T)), sizeof(T));
                if (big) std::reverse(copy, copy + sizeof(T));
                T value; std::memcpy(&value, copy, sizeof(T));
                return value;
            }
            std::string Word() {
                auto const* end = static_cast<uint8_t const*>(std::memchr(data + at, 0, size - at));
                if (!end) Damaged();
                std::string word(reinterpret_cast<char const*>(data + at), end - data - at);
                at = end - data + 1;
                return word;
            }
            void Align(size_t to = 4) { at = std::min(size, (at + to - 1) / to * to); }
            uint32_t Count() { auto const count = Get<int32_t>(); if (count < 0 || size_t(count) > size) Damaged(); return count; }
        };

        struct Node { std::string type, name; int level; int32_t bytes; bool align; std::vector<Node> below; };
    }

    static std::vector<uint8_t> Unpack(uint8_t const* from, size_t packed, size_t size, int kind) {
        if (size > size_t(512) << 20) throw std::runtime_error("the bundle is too large");
        if (kind == 0) { if (packed < size) Damaged(); return {from, from + size}; }
        if (kind == 1) return UnpackLzma(from, packed, size);
        if (kind == 2 || kind == 3) return UnpackLz4(from, packed, size);
        throw std::runtime_error("the bundle is packed in an unknown way");
    }

    static Node Tree(Bytes& file, uint32_t version) {
        uint32_t const count = file.Count(), names = file.Count();
        struct Flat { int level; uint32_t type, name; int32_t bytes; bool align; };
        std::vector<Flat> all;
        for (uint32_t i = 0; i < count; i++) {
            file.Take(2);
            Flat one;
            one.level = file.Get<uint8_t>(); file.Take(1);
            one.type = file.Get<uint32_t>(); one.name = file.Get<uint32_t>(); one.bytes = file.Get<int32_t>();
            file.Take(4);
            one.align = file.Get<int32_t>() & 0x4000;
            if (version >= 19) file.Take(8);
            all.push_back(one);
        }
        Bytes own{file.Take(names), names};
        auto named = [&](uint32_t offset) { if (offset & 0x80000000) return Common(offset & 0x7FFFFFFF); own.at = std::min<size_t>(offset, own.size); return own.Word(); };
        size_t next = 0;
        auto build = [&](auto&& self, int depth) -> Node {
            auto const& flat = all.at(next++);
            if (depth > 64) Damaged();
            Node node{named(flat.type), named(flat.name), flat.level, flat.bytes, flat.align, {}};
            while (next < all.size() && all[next].level > flat.level) node.below.push_back(self(self, depth + 1));
            return node;
        };
        return all.empty() ? Node{} : build(build, 0);
    }

    /// How a plain type is read: f is a real number, i and u whole ones with and without a sign. 0 for the others.
    static std::pair<char, int> Plain(std::string const& type) {
        static std::map<std::string, std::pair<char, int>> const all{
            {"SInt8", {'i', 1}}, {"UInt8", {'u', 1}}, {"char", {'u', 1}}, {"bool", {'u', 1}}, {"short", {'i', 2}}, {"SInt16", {'i', 2}}, {"UInt16", {'u', 2}}, {"unsigned short", {'u', 2}},
            {"int", {'i', 4}}, {"SInt32", {'i', 4}}, {"UInt32", {'u', 4}}, {"unsigned int", {'u', 4}}, {"Type*", {'u', 4}}, {"float", {'f', 4}}, {"double", {'f', 8}},
            {"long long", {'i', 8}}, {"SInt64", {'i', 8}}, {"UInt64", {'u', 8}}, {"unsigned long long", {'u', 8}}, {"FileSize", {'u', 8}}};
        auto const found = all.find(type);
        return found == all.end() ? std::pair<char, int>{0, 0} : found->second;
    }

    static Value Read(Node const& node, Bytes& file) {
        Value value;
        value.known = true;
        auto list = [&](Node const& array) {
            if (array.below.size() < 2) Damaged();
            uint32_t const count = file.Count();
            Node const& item = array.below[1];
            auto const [sort, bytes] = Plain(item.type);
            // Long rows of numbers are meshes and such
            if (sort && !(item.align && bytes < 4) && count > 4096) file.Take(uint64_t(count) * bytes);
            else for (uint32_t i = 0; i < count; i++) value.items.push_back(Read(item, file));
            if (array.align) file.Align();
        };
        if (auto const [sort, bytes] = Plain(node.type); sort) {
            if (sort == 'f') value.number = bytes == 4 ? file.Get<float>() : file.Get<double>();
            else {
                value.whole = bytes == 1 ? sort == 'i' ? file.Get<int8_t>() : file.Get<uint8_t>() : bytes == 2 ? sort == 'i' ? file.Get<int16_t>() : file.Get<uint16_t>()
                    : bytes == 4 ? sort == 'i' ? int64_t(file.Get<int32_t>()) : int64_t(file.Get<uint32_t>()) : file.Get<int64_t>();
                value.number = static_cast<double>(value.whole);
            }
        } else if (node.type == "string") {
            uint32_t const count = file.Count();
            value.text.assign(reinterpret_cast<char const*>(file.Take(count)), count);
            file.Align();
        } else if (node.type == "TypelessData") file.Take(file.Count());
        else if (node.below.size() == 1 && node.below[0].type == "Array") list(node.below[0]);
        else if (node.type == "Array") list(node);
        else for (auto const& child : node.below) value.fields.emplace_back(child.name, Read(child, file));
        if (node.align) file.Align();
        return value;
    }

    static void ReadObjects(std::vector<uint8_t> const& bytes, std::vector<int32_t> const& kinds, std::map<int64_t, Object>& objects) {
        Bytes file{bytes.data(), bytes.size(), 8, true};
        uint32_t const version = file.Get<uint32_t>();
        if (version < 17 || version > 22) throw std::runtime_error("this version of Unity isn't known");
        uint64_t start = file.Get<uint32_t>();
        bool const big = file.Get<uint8_t>();
        file.Take(3);
        if (version >= 22) { file.Take(12); start = file.Get<uint64_t>(); file.Take(8); }
        if (big) throw std::runtime_error("the bundle is for another kind of device");
        file.big = false;
        file.Word();
        file.Take(4);
        if (!file.Get<uint8_t>()) throw std::runtime_error("the bundle doesn't say how to read it");
        struct Type { int32_t kind; Node tree; };
        std::vector<Type> types;
        for (uint32_t left = file.Count(); left > 0; left--) {
            int32_t const kind = file.Get<int32_t>();
            file.Take(3);
            file.Take(kind == 114 ? 32 : 16);
            types.push_back({kind, Tree(file, version)});
            if (version >= 21) file.Take(uint64_t(4) * file.Count());
        }
        for (uint32_t left = file.Count(); left > 0; left--) {
            file.Align();
            int64_t const id = file.Get<int64_t>();
            uint64_t const at = version >= 22 ? file.Get<uint64_t>() : file.Get<uint32_t>();
            uint32_t const size = file.Get<uint32_t>(), type = file.Get<uint32_t>();
            if (type >= types.size()) Damaged();
            if (std::find(kinds.begin(), kinds.end(), types[type].kind) == kinds.end()) continue;
            if (start > bytes.size() || at > bytes.size() - start || size > bytes.size() - start - at) Damaged();
            Bytes own{bytes.data() + start + at, size};
            objects.insert_or_assign(id, Object{types[type].kind, Read(types[type].tree, own)});
        }
    }

    std::map<int64_t, Object> ReadBundle(fs::path const& path, std::vector<int32_t> const& kinds) {
        std::ifstream in(path, std::ios::binary | std::ios::ate);
        if (!in) throw std::runtime_error("the file can't be opened");
        std::vector<uint8_t> bytes(static_cast<size_t>(std::max<std::streamoff>(0, in.tellg())));
        in.seekg(0);
        if (!in.read(reinterpret_cast<char*>(bytes.data()), static_cast<std::streamsize>(bytes.size()))) throw std::runtime_error("the file can't be read");

        Bytes head{bytes.data(), bytes.size(), 0, true};
        if (bytes.size() < 64 || head.Word() != "UnityFS") throw std::runtime_error("this isn't a Unity bundle");
        uint32_t const version = head.Get<uint32_t>();
        head.Word();
        std::string const unity = head.Word();
        head.Take(8);
        uint32_t const packed = head.Get<uint32_t>(), size = head.Get<uint32_t>(), flags = head.Get<uint32_t>();
        if (version >= 7) head.Align(16);
        std::vector<uint8_t> list;
        if (flags & 0x80) { if (packed > bytes.size()) Damaged(); list = Unpack(bytes.data() + bytes.size() - packed, packed, size, flags & 63); }
        else {
            // Some 2019.4 bundles are padded here without saying so
            size_t const round = std::min(bytes.size(), (head.at + 15) / 16 * 16);
            if (version < 7 && unity.starts_with("2019.") && std::all_of(bytes.begin() + head.at, bytes.begin() + round, [](uint8_t b) { return b == 0; })) head.at = round;
            list = Unpack(head.Take(packed), packed, size, flags & 63);
        }
        if (flags & 0x200) head.Align(16);

        Bytes info{list.data(), list.size(), 16, true};
        struct Block { uint32_t size, packed; int kind; };
        struct Part { uint64_t at, size; std::string name; };
        std::vector<Block> blocks;
        std::vector<Part> parts;
        for (uint32_t left = info.Count(); left > 0; left--) { Block b; b.size = info.Get<uint32_t>(); b.packed = info.Get<uint32_t>(); b.kind = info.Get<uint16_t>() & 63; blocks.push_back(b); }
        for (uint32_t left = info.Count(); left > 0; left--) { Part p; p.at = info.Get<uint64_t>(); p.size = info.Get<uint64_t>(); info.Take(4); p.name = info.Word(); parts.push_back(p); }

        std::map<int64_t, Object> objects;
        size_t const first = head.at;
        for (auto const& part : parts) {
            // Pictures and sounds are kept beside
            if (part.name.ends_with(".resS") || part.name.ends_with(".resource")) continue;
            if (part.size > size_t(512) << 20) throw std::runtime_error("the bundle is too large");
            std::vector<uint8_t> own;
            own.reserve(part.size);
            head.at = first;
            uint64_t at = 0;
            for (auto const& block : blocks) {
                auto const* data = head.Take(block.packed);
                uint64_t const from = std::max(at, part.at), to = std::min(at + block.size, part.at + part.size);
                // Only the blocks this part is in
                if (from < to) { auto const open = Unpack(data, block.packed, block.size, block.kind); own.insert(own.end(), open.begin() + (from - at), open.begin() + (to - at)); }
                at += block.size;
            }
            if (own.size() != part.size) Damaged();
            ReadObjects(own, kinds, objects);
        }
        return objects;
    }
}
