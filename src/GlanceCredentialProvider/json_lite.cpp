#include "json_lite.h"

#include <cctype>
#include <cstring>

namespace glance
{
    namespace
    {
        struct Parser
        {
            const std::string& t;
            size_t i = 0;

            void Ws()
            {
                while (i < t.size() && (t[i] == ' ' || t[i] == '\t' || t[i] == '\n' || t[i] == '\r')) i++;
            }

            bool Eat(char c)
            {
                Ws();
                if (i < t.size() && t[i] == c) { i++; return true; }
                return false;
            }

            static int Hex(char c)
            {
                if (c >= '0' && c <= '9') return c - '0';
                if (c >= 'a' && c <= 'f') return c - 'a' + 10;
                if (c >= 'A' && c <= 'F') return c - 'A' + 10;
                return -1;
            }

            bool Hex4(uint32_t* v)
            {
                if (i + 4 > t.size()) return false;
                uint32_t r = 0;
                for (int k = 0; k < 4; k++)
                {
                    int h = Hex(t[i + k]);
                    if (h < 0) return false;
                    r = (r << 4) | static_cast<uint32_t>(h);
                }
                i += 4;
                *v = r;
                return true;
            }

            static void Utf8(uint32_t cp, std::string& out)
            {
                if (cp < 0x80) out += static_cast<char>(cp);
                else if (cp < 0x800)
                {
                    out += static_cast<char>(0xC0 | (cp >> 6));
                    out += static_cast<char>(0x80 | (cp & 0x3F));
                }
                else if (cp < 0x10000)
                {
                    out += static_cast<char>(0xE0 | (cp >> 12));
                    out += static_cast<char>(0x80 | ((cp >> 6) & 0x3F));
                    out += static_cast<char>(0x80 | (cp & 0x3F));
                }
                else
                {
                    out += static_cast<char>(0xF0 | (cp >> 18));
                    out += static_cast<char>(0x80 | ((cp >> 12) & 0x3F));
                    out += static_cast<char>(0x80 | ((cp >> 6) & 0x3F));
                    out += static_cast<char>(0x80 | (cp & 0x3F));
                }
            }

            bool String(std::string& out)
            {
                Ws();
                if (i >= t.size() || t[i] != '"') return false;
                i++;
                while (i < t.size())
                {
                    char c = t[i++];
                    if (c == '"') return true;
                    if (static_cast<unsigned char>(c) < 0x20) return false;
                    if (c != '\\') { out += c; continue; }
                    if (i >= t.size()) return false;
                    char e = t[i++];
                    switch (e)
                    {
                    case '"': out += '"'; break;
                    case '\\': out += '\\'; break;
                    case '/': out += '/'; break;
                    case 'b': out += '\b'; break;
                    case 'f': out += '\f'; break;
                    case 'n': out += '\n'; break;
                    case 'r': out += '\r'; break;
                    case 't': out += '\t'; break;
                    case 'u':
                    {
                        uint32_t cp;
                        if (!Hex4(&cp)) return false;
                        if (cp >= 0xD800 && cp <= 0xDBFF)
                        {
                            uint32_t lo;
                            if (i + 2 > t.size() || t[i] != '\\' || t[i + 1] != 'u') return false;
                            i += 2;
                            if (!Hex4(&lo) || lo < 0xDC00 || lo > 0xDFFF) return false;
                            cp = 0x10000 + ((cp - 0xD800) << 10) + (lo - 0xDC00);
                        }
                        else if (cp >= 0xDC00 && cp <= 0xDFFF) return false;
                        Utf8(cp, out);
                        break;
                    }
                    default: return false;
                    }
                }
                return false;
            }

            bool Literal(const char* word)
            {
                size_t n = std::strlen(word);
                if (t.compare(i, n, word) != 0) return false;
                i += n;
                return true;
            }

            bool Number(std::string& out)
            {
                size_t start = i;
                if (i < t.size() && t[i] == '-') i++;
                bool digits = false;
                while (i < t.size() && (std::isdigit(static_cast<unsigned char>(t[i])) || t[i] == '.' || t[i] == 'e' || t[i] == 'E' || t[i] == '+' || t[i] == '-'))
                {
                    digits = digits || std::isdigit(static_cast<unsigned char>(t[i]));
                    i++;
                }
                out = t.substr(start, i - start);
                return digits;
            }

            bool Value(JsonValue& v)
            {
                Ws();
                if (i >= t.size()) return false;
                char c = t[i];
                if (c == '"') { v.kind = JsonValue::Kind::String; return String(v.s); }
                if (c == 't') { v.kind = JsonValue::Kind::Bool; v.b = true; return Literal("true"); }
                if (c == 'f') { v.kind = JsonValue::Kind::Bool; v.b = false; return Literal("false"); }
                if (c == 'n') { v.kind = JsonValue::Kind::Null; return Literal("null"); }
                if (c == '-' || std::isdigit(static_cast<unsigned char>(c))) { v.kind = JsonValue::Kind::Number; return Number(v.s); }
                return false; // objects/arrays are not part of the protocol
            }
        };
    }

    std::string JsonObject::GetString(const std::string& key) const
    {
        auto it = _values.find(key);
        return it != _values.end() && it->second.kind == JsonValue::Kind::String ? it->second.s : std::string();
    }

    bool JsonObject::GetBool(const std::string& key) const
    {
        auto it = _values.find(key);
        return it != _values.end() && it->second.kind == JsonValue::Kind::Bool && it->second.b;
    }

    void JsonObject::Clear() { _values.clear(); }

    void JsonObject::SecureClear()
    {
        for (auto& kv : _values)
        {
            volatile char* p = kv.second.s.empty() ? nullptr : &kv.second.s[0];
            for (size_t k = 0; p && k < kv.second.s.size(); k++) p[k] = 0;
        }
        _values.clear();
    }

    bool ParseFlatJson(const std::string& text, JsonObject& out)
    {
        out.Clear();
        Parser p{text};
        if (!p.Eat('{')) return false;
        if (p.Eat('}')) { p.Ws(); return p.i == text.size(); }
        do
        {
            std::string key;
            if (!p.String(key) || !p.Eat(':')) { out.SecureClear(); return false; }
            JsonValue v;
            if (!p.Value(v)) { out.SecureClear(); return false; }
            out.Values()[key] = std::move(v);
        } while (p.Eat(','));
        if (!p.Eat('}')) { out.SecureClear(); return false; }
        p.Ws();
        if (p.i != text.size()) { out.SecureClear(); return false; }
        return true;
    }

    std::string EncodeFrame(const std::string& payload)
    {
        uint32_t n = static_cast<uint32_t>(payload.size());
        std::string out;
        out.reserve(4 + payload.size());
        for (int k = 0; k < 4; k++) out += static_cast<char>((n >> (8 * k)) & 0xFF);
        out += payload;
        return out;
    }

    bool DecodeFrameLength(const char header[4], uint32_t* length)
    {
        uint32_t n = 0;
        for (int k = 0; k < 4; k++) n |= static_cast<uint32_t>(static_cast<unsigned char>(header[k])) << (8 * k);
        if (n > kMaxFrameBytes) return false;
        *length = n;
        return true;
    }
}
