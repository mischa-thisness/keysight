import Foundation

/// JSON-with-comments helpers shared by the live config reader and the rebind writers, so a file
/// that is listed as rebindable is parsed the same way before it is rewritten.
enum JSONCText {
    /// Removes `//` and `/* */` comments and trailing commas that sit outside string literals.
    static func strip(_ raw: String) -> String {
        let src = Array(raw.unicodeScalars)

        // Pass 1: drop comments (string literals are copied verbatim, escapes included).
        var clean: [Unicode.Scalar] = []
        clean.reserveCapacity(src.count)
        var i = 0
        var inString = false
        if let first = src.first, first.value == 0xFEFF { i = 1 }
        while i < src.count {
            let c = src[i]
            if inString {
                clean.append(c)
                if c == "\\", i + 1 < src.count {
                    clean.append(src[i + 1])
                    i += 2
                    continue
                }
                if c == "\"" { inString = false }
                i += 1
                continue
            }
            if c == "\"" {
                inString = true
                clean.append(c)
                i += 1
                continue
            }
            if c == "/", i + 1 < src.count, src[i + 1] == "/" {
                i += 2
                while i < src.count, src[i] != "\n" { i += 1 }
                continue
            }
            if c == "/", i + 1 < src.count, src[i + 1] == "*" {
                i += 2
                while i < src.count {
                    if src[i] == "*", i + 1 < src.count, src[i + 1] == "/" { break }
                    i += 1
                }
                i = min(i + 2, src.count)
                clean.append(" ")
                continue
            }
            clean.append(c)
            i += 1
        }

        // Pass 2: drop a comma whose next non-whitespace character closes an object or array.
        var out = String.UnicodeScalarView()
        inString = false
        i = 0
        while i < clean.count {
            let c = clean[i]
            if inString {
                out.append(c)
                if c == "\\", i + 1 < clean.count {
                    out.append(clean[i + 1])
                    i += 2
                    continue
                }
                if c == "\"" { inString = false }
                i += 1
                continue
            }
            if c == "\"" {
                inString = true
            } else if c == "," {
                var j = i + 1
                while j < clean.count, clean[j] == " " || clean[j] == "\n" || clean[j] == "\r" || clean[j] == "\t" { j += 1 }
                if j < clean.count, clean[j] == "}" || clean[j] == "]" {
                    i += 1
                    continue
                }
            }
            out.append(c)
            i += 1
        }
        return String(out)
    }

    /// Parses JSONC text. Returns nil when the text is not valid JSON after comments are removed.
    static func parse(_ raw: String) -> Any? {
        guard let data = strip(raw).data(using: .utf8) else { return nil }
        return try? JSONSerialization.jsonObject(with: data)
    }

    /// True when the text holds nothing but whitespace and comments.
    static func isBlank(_ raw: String) -> Bool {
        strip(raw).trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
    }
}
