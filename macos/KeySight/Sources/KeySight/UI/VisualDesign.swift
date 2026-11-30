import AppKit
import SwiftUI

// MARK: - Native Frosted Glass Visual Effect Background

public struct VisualEffectBlur: NSViewRepresentable {
    public var material: NSVisualEffectView.Material
    public var blendingMode: NSVisualEffectView.BlendingMode
    public var state: NSVisualEffectView.State = .active

    public init(
        material: NSVisualEffectView.Material = .hudWindow,
        blendingMode: NSVisualEffectView.BlendingMode = .behindWindow,
        state: NSVisualEffectView.State = .active
    ) {
        self.material = material
        self.blendingMode = blendingMode
        self.state = state
    }

    public func makeNSView(context: Context) -> NSVisualEffectView {
        let view = NSVisualEffectView()
        view.material = material
        view.blendingMode = blendingMode
        view.state = state
        return view
    }

    public func updateNSView(_ nsView: NSVisualEffectView, context: Context) {
        nsView.material = material
        nsView.blendingMode = blendingMode
        nsView.state = state
    }
}

// MARK: - Tactile 3D macOS Keycap Strip

public struct KeycapStripView: View {
    public let tokens: [String]
    public var size: KeycapSize = .regular
    public var highlight: Bool = false

    public enum KeycapSize {
        case compact, regular, large, hero

        var fontSize: CGFloat {
            switch self {
            case .compact: return 11
            case .regular: return 12
            case .large:   return 16
            case .hero:    return 24
            }
        }

        var hPad: CGFloat {
            switch self {
            case .compact: return 5
            case .regular: return 6.5
            case .large:   return 9
            case .hero:    return 14
            }
        }

        var vPad: CGFloat {
            switch self {
            case .compact: return 2.5
            case .regular: return 3.5
            case .large:   return 6
            case .hero:    return 9
            }
        }

        var radius: CGFloat {
            switch self {
            case .compact: return 5
            case .regular: return 6
            case .large:   return 8
            case .hero:    return 11
            }
        }
    }

    public init(tokens: [String], size: KeycapSize = .regular, highlight: Bool = false) {
        self.tokens = tokens
        self.size = size
        self.highlight = highlight
    }

    public var body: some View {
        let sepIndices = KeyCodeMap.separatorIndices(in: tokens)
        HStack(spacing: size == .hero ? 7 : 3.5) {
            ForEach(Array(tokens.enumerated()), id: \.offset) { idx, tok in
                if sepIndices.contains(idx) {
                    Text(tok)
                        .font(.system(size: size.fontSize - 1, weight: .medium, design: .rounded))
                        .foregroundColor(.white.opacity(0.45))
                        .padding(.horizontal, 1)
                } else {
                    Text(tok)
                        .font(.system(size: size.fontSize, weight: .semibold, design: .rounded))
                        .foregroundColor(highlight ? Color.black.opacity(0.92) : Color.white.opacity(0.96))
                        .padding(.horizontal, size.hPad)
                        .padding(.vertical, size.vPad)
                        .background(
                            RoundedRectangle(cornerRadius: size.radius, style: .continuous)
                                .fill(
                                    highlight
                                        ? LinearGradient(colors: [Color(hex: "#58F2C8"), Color(hex: "#3BC8F6")], startPoint: .top, endPoint: .bottom)
                                        : LinearGradient(colors: [Color.white.opacity(0.19), Color.white.opacity(0.09)], startPoint: .top, endPoint: .bottom)
                                )
                        )
                        .overlay(
                            RoundedRectangle(cornerRadius: size.radius, style: .continuous)
                                .strokeBorder(highlight ? Color.white.opacity(0.6) : Color.white.opacity(0.24), lineWidth: 0.75)
                        )
                        .shadow(color: Color.black.opacity(0.45), radius: 1.5, x: 0, y: 1.5)
                }
            }
        }
        .fixedSize()
    }
}

// MARK: - Source Pill Badge

public struct SourceBadgeView: View {
    public let source: ShortcutSource

    public init(source: ShortcutSource) {
        self.source = source
    }

    public var body: some View {
        Text(source.badgeLabel)
            .font(.system(size: 9.5, weight: .bold, design: .rounded))
            .foregroundColor(source.accentColor)
            .padding(.horizontal, 5.5)
            .padding(.vertical, 2)
            .background(
                Capsule().fill(source.accentColor.opacity(0.16))
            )
            .overlay(
                Capsule().strokeBorder(source.accentColor.opacity(0.35), lineWidth: 0.6)
            )
    }
}

// MARK: - Mastery Ring Indicator

public struct MasteryDotView: View {
    public let isMastered: Bool
    public let score: Double
    public let uses: Int

    public var body: some View {
        ZStack {
            Circle()
                .stroke(Color.white.opacity(0.14), lineWidth: 2)
            if isMastered || score > 0.001 {
                Circle()
                    .trim(from: 0, to: isMastered ? 1.0 : min(1.0, max(0.08, score)))
                    .stroke(isMastered ? Color(hex: "#45E6A6") : Color(hex: "#6BA8FF"), style: StrokeStyle(lineWidth: 2, lineCap: .round))
                    .rotationEffect(.degrees(-90))
            }
            if isMastered {
                Image(systemName: "checkmark")
                    .font(.system(size: 6.5, weight: .black))
                    .foregroundColor(Color(hex: "#45E6A6"))
            }
        }
        .frame(width: 14, height: 14)
        .help(isMastered ? "Mastered (\(uses)× live uses)" : "Learning — \(Int(score * 100))% (\(uses)× live uses)")
    }
}
