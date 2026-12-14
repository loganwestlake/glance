// Minimal reader for the flat JSON objects GlanceService sends on the GlanceAuth pipe,
// plus the 4-byte little-endian length framing. Portable C++17 so it is unit-tested off Windows.
#pragma once

#include <cstdint>
#include <map>
#include <string>

namespace glance
{
    constexpr uint32_t kMaxFrameBytes = 64 * 1024;

    struct JsonValue
    {
        enum class Kind { Null, Bool, Number, String } kind = Kind::Null;
        bool b = false;
        std::string s; // UTF-8 for strings; raw text for numbers
    };

    class JsonObject
    {
    public:
        bool Has(const std::string& key) const { return _values.count(key) != 0; }
        std::string GetString(const std::string& key) const;
        bool GetBool(const std::string& key) const;
        void Clear();
        // Overwrites every string value in memory before clearing (passwords).
        void SecureClear();
        std::map<std::string, JsonValue>& Values() { return _values; }

    private:
        std::map<std::string, JsonValue> _values;
    };

    // Parses one flat object (string/bool/null/number values only). Returns false on anything else.
    bool ParseFlatJson(const std::string& text, JsonObject& out);

    std::string EncodeFrame(const std::string& payload);
    bool DecodeFrameLength(const char header[4], uint32_t* length);
}
