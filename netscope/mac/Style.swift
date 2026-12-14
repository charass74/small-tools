import AppKit
import QuartzCore
import SwiftUI

// Visual language shared with the browser and Windows editions: aurora light behind frosted glass.
// Everything here must run on macOS 11, so newer SwiftUI APIs are avoided.
//
// View state is kept in explicit `State` boxes (`private let fooBox = State<T>(initialValue:)` plus a forwarding
// property) instead of `@State`: recent SDKs implement `@State` as a compiler macro whose plugin ships only with
// Xcode, so the attribute does not build with the Command Line Tools alone.

func rgb(_ r: Double, _ g: Double, _ b: Double, _ a: Double = 1) -> Color {
    Color(.sRGB, red: r / 255, green: g / 255, blue: b / 255, opacity: a)
}

/// True when "Reduce motion" is on: decorative motion is skipped and changes happen at once.
var calm: Bool { NSWorkspace.shared.accessibilityDisplayShouldReduceMotion }

func clamp01(_ value: Double) -> Double { max(0, min(1, value)) }
func easeOut(_ t: Double) -> Double { 1 - pow(1 - clamp01(t), 3) }
func easeInOut(_ t: Double) -> Double {
    let x = clamp01(t)
    return x < 0.5 ? 4 * x * x * x : 1 - pow(-2 * x + 2, 3) / 2
}
func springOut(_ t: Double) -> Double {
    let x = clamp01(t)
    return 1 + 2.2 * pow(x - 1, 3) + 1.2 * pow(x - 1, 2)
}

struct Palette {
    var dark = false
    var ink = rgb(15, 42, 38)
    var inkSoft = rgb(44, 70, 65)
    var muted = rgb(86, 107, 101)
    var faint = rgb(135, 152, 147)
    var pine = rgb(21, 94, 82)
    var signal = rgb(23, 166, 115)
    var glow = rgb(63, 214, 155)
    var amber = rgb(213, 147, 37)
    var coral = rgb(212, 85, 63)
    var slate = rgb(154, 170, 165)
    var glass = rgb(255, 255, 255, 0.57)
    var glassStrong = rgb(255, 255, 255, 0.82)
    var hair = rgb(15, 42, 38, 0.1)
    var hairStrong = rgb(15, 42, 38, 0.17)
    var well = rgb(15, 42, 38, 0.05)
    var wellEdge = rgb(15, 42, 38, 0.07)
    var track = rgb(15, 42, 38, 0.1)
    var okBg = rgb(23, 166, 115, 0.13)
    var okFg = rgb(14, 106, 74)
    var partialBg = rgb(213, 147, 37, 0.16)
    var partialFg = rgb(135, 86, 9)
    var failBg = rgb(212, 85, 63, 0.13)
    var failFg = rgb(162, 58, 39)
    var neutralBg = rgb(15, 42, 38, 0.06)
    var neutralFg = rgb(79, 100, 94)
    var edges: [Color] = [rgb(255, 255, 255, 0.98), rgb(255, 255, 255, 0.35), rgb(255, 255, 255, 0.1), rgb(255, 255, 255, 0.72)]
    var sky: [Color] = [rgb(238, 245, 242), rgb(233, 238, 248), rgb(244, 236, 233)]
    var aurora: [Color] = [rgb(45, 212, 167, 0.67), rgb(56, 189, 248, 0.55), rgb(251, 170, 150, 0.53), rgb(167, 139, 250, 0.5)]
    var ribbon = rgb(255, 255, 255, 0.59)
    var shade = rgb(13, 66, 57)
    var lens: [Color] = [rgb(255, 255, 255, 0.96), rgb(255, 255, 255, 0.5)]

    static let spectrum: [Color] = [rgb(45, 212, 167), rgb(56, 189, 248), rgb(167, 139, 250), rgb(249, 168, 212), rgb(252, 211, 77), rgb(45, 212, 167)]
    static let cool: [Color] = [rgb(45, 212, 167), rgb(56, 189, 248), rgb(129, 140, 248), rgb(192, 132, 252), rgb(56, 189, 248), rgb(45, 212, 167)]

    static let light = Palette()
    static let night: Palette = {
        var p = Palette()
        p.dark = true
        p.ink = rgb(228, 240, 236); p.inkSoft = rgb(195, 214, 208); p.muted = rgb(143, 164, 157); p.faint = rgb(102, 128, 122)
        p.pine = rgb(93, 211, 169); p.signal = rgb(61, 214, 154); p.glow = rgb(124, 242, 195)
        p.amber = rgb(240, 180, 81); p.coral = rgb(240, 122, 98); p.slate = rgb(108, 129, 123)
        p.glass = rgb(20, 35, 31, 0.57); p.glassStrong = rgb(28, 46, 42, 0.87)
        p.hair = rgb(255, 255, 255, 0.08); p.hairStrong = rgb(255, 255, 255, 0.15)
        p.well = rgb(0, 0, 0, 0.2); p.wellEdge = rgb(255, 255, 255, 0.055); p.track = rgb(255, 255, 255, 0.09)
        p.okBg = rgb(61, 214, 154, 0.15); p.okFg = rgb(123, 230, 190)
        p.partialBg = rgb(240, 180, 81, 0.15); p.partialFg = rgb(243, 194, 122)
        p.failBg = rgb(240, 122, 98, 0.15); p.failFg = rgb(245, 154, 134)
        p.neutralBg = rgb(255, 255, 255, 0.075); p.neutralFg = rgb(169, 188, 182)
        p.edges = [rgb(255, 255, 255, 0.26), rgb(255, 255, 255, 0.07), rgb(255, 255, 255, 0.02), rgb(124, 242, 195, 0.26)]
        p.sky = [rgb(3, 16, 13), rgb(4, 10, 20), rgb(11, 7, 20)]
        p.aurora = [rgb(16, 185, 129, 0.43), rgb(14, 140, 233, 0.36), rgb(219, 39, 119, 0.22), rgb(124, 58, 237, 0.38)]
        p.ribbon = rgb(94, 234, 212, 0.12)
        p.shade = rgb(0, 0, 0)
        p.lens = [rgb(60, 92, 84, 0.63), rgb(18, 32, 28, 0.35)]
        return p
    }()
    static func of(_ scheme: ColorScheme) -> Palette { scheme == .dark ? night : light }

    func status(_ value: String?) -> Color {
        switch value {
        case "ok", "working", "done": return signal
        case "partial": return amber
        case "fail": return coral
        case "unknown", "unavailable", "skipped", "stopped": return slate
        default: return track
        }
    }
    func statusBackground(_ value: String?) -> Color {
        switch value {
        case "ok", "working": return okBg
        case "partial": return partialBg
        case "fail": return failBg
        default: return neutralBg
        }
    }
    func statusText(_ value: String?) -> Color {
        switch value {
        case "ok", "working": return okFg
        case "partial": return partialFg
        case "fail": return failFg
        default: return neutralFg
        }
    }
}

func statusTitle(_ status: String?) -> String {
    switch status {
    case "ok": return "已验证"; case "working": return "检测中"; case "partial": return "部分通过"
    case "fail": return "未通过"; case "unknown", "unavailable": return "未确认"; case "skipped", "stopped": return "已停止"
    default: return "待检测"
    }
}

// MARK: - Glass surfaces

/// The region outside a rounded rectangle. Used to keep shadows from showing through translucent glass.
struct OutsideShape: Shape {
    var radius: CGFloat
    func path(in rect: CGRect) -> Path {
        var path = Path(rect.insetBy(dx: -180, dy: -180))
        path.addRoundedRect(in: rect, cornerSize: CGSize(width: radius, height: radius), style: .continuous)
        return path
    }
}

struct GlassBackground: View {
    let palette: Palette
    var radius: CGFloat = 26
    var strong = false
    var lift: CGFloat = 1
    var body: some View {
        let shape = RoundedRectangle(cornerRadius: radius, style: .continuous)
        let shadowColor = palette.shade.opacity(Double((palette.dark ? 0.5 : 0.15) * lift))
        return ZStack {
            if lift > 0 {
                shape.fill(Color.black)
                    .shadow(color: shadowColor, radius: 22 * lift, x: 0, y: 14 * lift)
                    .mask(OutsideShape(radius: radius).fill(Color.white, style: FillStyle(eoFill: true)))
            }
            shape.fill(strong ? palette.glassStrong : palette.glass)
            shape.fill(LinearGradient(gradient: Gradient(colors: [Color.white.opacity(palette.dark ? 0.05 : 0.3), Color.white.opacity(0)]),
                                      startPoint: .top, endPoint: UnitPoint(x: 0.5, y: 0.32)))
        }
    }
}

/// A light-catching rim: bright at the top left, nearly gone in the middle, a faint glow at the bottom right.
struct GlassEdge: View {
    let palette: Palette
    var radius: CGFloat = 26
    var body: some View {
        RoundedRectangle(cornerRadius: radius, style: .continuous)
            .strokeBorder(LinearGradient(gradient: Gradient(stops: [
                Gradient.Stop(color: palette.edges[0], location: 0), Gradient.Stop(color: palette.edges[1], location: 0.32),
                Gradient.Stop(color: palette.edges[2], location: 0.6), Gradient.Stop(color: palette.edges[3], location: 1)]),
                startPoint: .topLeading, endPoint: .bottomTrailing), lineWidth: 1.2)
            .allowsHitTesting(false)
    }
}

struct GlassPanel: ViewModifier {
    let palette: Palette
    var radius: CGFloat = 26
    var strong = false
    var lift: CGFloat = 1
    func body(content: Content) -> some View {
        content
            .background(GlassBackground(palette: palette, radius: radius, strong: strong, lift: lift))
            .overlay(GlassEdge(palette: palette, radius: radius))
    }
}

struct Well: ViewModifier {
    let palette: Palette
    var radius: CGFloat = 18
    func body(content: Content) -> some View {
        content
            .background(RoundedRectangle(cornerRadius: radius, style: .continuous).fill(palette.well))
            .overlay(RoundedRectangle(cornerRadius: radius, style: .continuous).strokeBorder(palette.wellEdge, lineWidth: 1))
    }
}

extension View {
    func glass(_ palette: Palette, radius: CGFloat = 26, strong: Bool = false, lift: CGFloat = 1) -> some View {
        modifier(GlassPanel(palette: palette, radius: radius, strong: strong, lift: lift))
    }
    func well(_ palette: Palette, radius: CGFloat = 18) -> some View {
        modifier(Well(palette: palette, radius: radius))
    }
    /// Rises into place once `shown` is true, staggered by `index`.
    func entrance(_ shown: Bool, _ index: Int) -> some View {
        modifier(Entrance(shown: shown, index: index))
    }
    @ViewBuilder func copyable() -> some View {
        if #available(macOS 12.0, *) { self.textSelection(.enabled) } else { self }
    }
}

/// A real frosted backdrop for the floating top bar.
struct FrostedGlass: NSViewRepresentable {
    var radius: CGFloat
    func makeNSView(context: Context) -> NSVisualEffectView {
        let view = NSVisualEffectView()
        view.blendingMode = .withinWindow
        view.state = .active
        view.material = .popover
        view.maskImage = FrostedGlass.mask(radius)
        return view
    }
    func updateNSView(_ view: NSVisualEffectView, context: Context) {}
    static func mask(_ radius: CGFloat) -> NSImage {
        let edge = radius * 2 + 1
        let image = NSImage(size: NSSize(width: edge, height: edge), flipped: false) { rect in
            NSColor.black.setFill()
            NSBezierPath(roundedRect: rect, xRadius: radius, yRadius: radius).fill()
            return true
        }
        image.capInsets = NSEdgeInsets(top: radius, left: radius, bottom: radius, right: radius)
        image.resizingMode = .stretch
        return image
    }
}

struct Entrance: ViewModifier {
    let shown: Bool
    let index: Int
    private let visibleBox = State<Bool>(initialValue: false)
    private var visible: Bool { get { visibleBox.wrappedValue } nonmutating set { visibleBox.wrappedValue = newValue } }
    func body(content: Content) -> some View {
        content
            .opacity(visible ? 1 : 0)
            .offset(y: visible ? 0 : 18)
            .onAppear { reveal(shown) }
            .onChange(of: shown) { reveal($0) }
    }
    private func reveal(_ on: Bool) {
        guard on, !visible else { return }
        if calm { visible = true; return }
        withAnimation(Animation.spring(response: 0.62, dampingFraction: 0.86).delay(0.05 + Double(index) * 0.07)) { visible = true }
    }
}

// MARK: - Animated text

/// Counts up to a new value instead of jumping to it.
struct CountingText: View {
    let value: Int
    var suffix = ""
    let font: Font
    let color: Color
    private let shownBox = State<Double>(initialValue: 0)
    private var shown: Double { get { shownBox.wrappedValue } nonmutating set { shownBox.wrappedValue = newValue } }
    var body: some View {
        Text("")
            .modifier(CountModifier(value: shown, suffix: suffix, font: font, color: color))
            .onAppear { animate(to: value) }
            .onChange(of: value) { animate(to: $0) }
    }
    private func animate(to target: Int) {
        if calm { shown = Double(target); return }
        withAnimation(.easeOut(duration: 0.7)) { shown = Double(target) }
    }
}

private struct CountModifier: AnimatableModifier {
    var value: Double
    let suffix: String
    let font: Font
    let color: Color
    var animatableData: Double {
        get { value }
        set { value = newValue }
    }
    func body(content: Content) -> some View {
        Text("\(Int(value.rounded()))\(suffix)").font(font).foregroundColor(color).lineLimit(1)
    }
}

/// Scrambles an address for a moment, then locks the characters in from left to right.
struct DecodingText: View {
    let text: String
    let font: Font
    let color: Color
    private let shownBox = State<String>(initialValue: "")
    private var shown: String { get { shownBox.wrappedValue } nonmutating set { shownBox.wrappedValue = newValue } }
    private let tokenBox = State<Int>(initialValue: 0)
    private var token: Int { get { tokenBox.wrappedValue } nonmutating set { tokenBox.wrappedValue = newValue } }
    var body: some View {
        Text(shown.isEmpty ? text : shown)
            .font(font).foregroundColor(color).lineLimit(1).minimumScaleFactor(0.55)
            .onAppear { run(text) }
            .onChange(of: text) { run($0) }
    }
    private func run(_ target: String) {
        token += 1
        let mine = token
        let chars = Array(target)
        guard !calm, chars.count <= 45, chars.contains(where: { $0.isNumber }) else { shown = target; return }
        let digits = Array("0123456789"), hex = Array("0123456789abcdef")
        let steps = 20
        for step in 0...steps {
            DispatchQueue.main.asyncAfter(deadline: .now() + Double(step) * 0.031) {
                guard mine == token else { return }
                let progress = Double(step) / Double(steps)
                let locked = Int(progress * progress * Double(chars.count))
                var out = [Character]()
                for (index, c) in chars.enumerated() {
                    if step == steps || index < locked || !c.isHexDigit { out.append(c) }
                    else { out.append(c.isNumber ? digits.randomElement()! : hex.randomElement()!) }
                }
                shown = String(out)
            }
        }
    }
}

// MARK: - Shapes

struct PulseShape: Shape {
    func path(in rect: CGRect) -> Path {
        let unit = rect.width / 64
        let points = [CGPoint(x: 12, y: 33), CGPoint(x: 22, y: 33), CGPoint(x: 28, y: 17), CGPoint(x: 36, y: 48), CGPoint(x: 42, y: 31), CGPoint(x: 52, y: 31)]
        var path = Path()
        path.addLines(points.map { CGPoint(x: rect.minX + $0.x * unit, y: rect.minY + $0.y * unit) })
        return path
    }
}

/// An arc measured in degrees clockwise from twelve o'clock.
struct ArcShape: Shape {
    var start: Double
    var end: Double
    var radius: CGFloat
    var animatableData: AnimatablePair<Double, Double> {
        get { AnimatablePair(start, end) }
        set { start = newValue.first; end = newValue.second }
    }
    func path(in rect: CGRect) -> Path {
        var path = Path()
        guard end > start else { return path }
        path.addArc(center: CGPoint(x: rect.midX, y: rect.midY), radius: radius,
                    startAngle: .degrees(start - 90), endAngle: .degrees(end - 90), clockwise: false)
        return path
    }
}

/// A full rectangle with a round hole; filled even-odd it reveals what lies beneath the hole.
struct IrisHole: Shape {
    var center: CGPoint
    var radius: CGFloat
    func path(in rect: CGRect) -> Path {
        var path = Path(rect.insetBy(dx: -4, dy: -4))
        if radius > 0.5 {
            path.addEllipse(in: CGRect(x: center.x - radius, y: center.y - radius, width: radius * 2, height: radius * 2))
        }
        return path
    }
}

// MARK: - Brand

struct LogoTile: View {
    var size: CGFloat
    var trace: CGFloat = 1
    var glow: Double = 0
    var body: some View {
        let shape = RoundedRectangle(cornerRadius: size * 0.27, style: .continuous)
        let line = rgb(195, 244, 169)
        let stroke = StrokeStyle(lineWidth: max(1.2, size * 0.07), lineCap: .round, lineJoin: .round)
        return ZStack {
            shape.fill(LinearGradient(gradient: Gradient(colors: [rgb(29, 111, 98), rgb(13, 63, 55)]), startPoint: .topLeading, endPoint: .bottomTrailing))
            shape.strokeBorder(Color.white.opacity(0.24), lineWidth: max(0.7, size * 0.012))
            PulseShape().stroke(line.opacity(0.16), style: stroke)
            PulseShape().trim(from: 0, to: trace).stroke(line, style: stroke)
                .shadow(color: line.opacity(0.7 * glow), radius: size * 0.09)
        }
        .frame(width: size, height: size)
        .shadow(color: rgb(13, 66, 57).opacity(0.3), radius: size * 0.1, x: 0, y: size * 0.07)
    }
}

/// The small living sphere in the status capsule.
struct Orb: View {
    let mode: String
    private let spinBox = State<Bool>(initialValue: false)
    private var spin: Bool { get { spinBox.wrappedValue } nonmutating set { spinBox.wrappedValue = newValue } }
    private let breatheBox = State<Bool>(initialValue: false)
    private var breathe: Bool { get { breatheBox.wrappedValue } nonmutating set { breatheBox.wrappedValue = newValue } }
    var body: some View {
        let colors: [Color]
        switch mode {
        case "done": colors = [rgb(124, 242, 195), rgb(23, 166, 115), rgb(124, 242, 195)]
        case "warn": colors = [rgb(245, 197, 110), rgb(213, 147, 37), rgb(245, 197, 110)]
        case "idle": colors = [rgb(170, 205, 192), rgb(150, 185, 205), rgb(185, 175, 220), rgb(170, 205, 192)]
        default: colors = [rgb(123, 230, 190), rgb(90, 169, 240), rgb(185, 164, 245), rgb(243, 179, 143), rgb(123, 230, 190)]
        }
        return ZStack {
            Circle().fill(AngularGradient(gradient: Gradient(colors: colors), center: .center))
                .rotationEffect(.degrees(spin ? 360 : 0))
            Circle()
                .fill(RadialGradient(gradient: Gradient(colors: [Color.white.opacity(0.92), Color.white.opacity(0.12)]),
                                     center: UnitPoint(x: 0.36, y: 0.3), startRadius: 0, endRadius: 9))
                .padding(breathe ? 7.5 : 5.5)
        }
        .frame(width: 26, height: 26)
        .onAppear {
            guard mode == "run", !calm else { return }
            withAnimation(Animation.linear(duration: 2.2).repeatForever(autoreverses: false)) { spin = true }
            withAnimation(Animation.easeInOut(duration: 0.6).repeatForever(autoreverses: true)) { breathe = true }
        }
    }
}

// MARK: - Controls

/// The main action: a deep green pill inside a slowly turning spectrum ring.
struct HaloButtonStyle: ButtonStyle {
    let palette: Palette
    func makeBody(configuration: Configuration) -> some View {
        HaloButton(configuration: configuration, palette: palette)
    }
}

private struct HaloButton: View {
    let configuration: ButtonStyleConfiguration
    let palette: Palette
    @Environment(\.isEnabled) private var enabled
    private let hoverBox = State<Bool>(initialValue: false)
    private var hover: Bool { get { hoverBox.wrappedValue } nonmutating set { hoverBox.wrappedValue = newValue } }
    private let spinBox = State<Bool>(initialValue: false)
    private var spin: Bool { get { spinBox.wrappedValue } nonmutating set { spinBox.wrappedValue = newValue } }
    var body: some View {
        let fill = palette.dark ? [rgb(47, 174, 141), rgb(23, 106, 86)] : [rgb(35, 131, 113), rgb(16, 75, 65)]
        return configuration.label
            .font(.system(size: 15, weight: .semibold))
            .foregroundColor(.white)
            .padding(.leading, 10).padding(.trailing, 26)
            .frame(height: 52)
            .background(Capsule().fill(LinearGradient(gradient: Gradient(colors: fill), startPoint: .top, endPoint: .bottom)))
            .overlay(Capsule().strokeBorder(Color.white.opacity(hover && enabled ? 0.4 : 0.22), lineWidth: 1))
            .background(halo)
            .scaleEffect(configuration.isPressed ? 0.965 : 1)
            .opacity(enabled ? 1 : 0.74)
            .contentShape(Capsule())
            .onHover { hover = $0 }
            .onAppear {
                guard !calm else { return }
                withAnimation(Animation.linear(duration: 4.5).repeatForever(autoreverses: false)) { spin = true }
            }
    }
    private var halo: some View {
        GeometryReader { geo in
            self.rings(geo.size)
        }
    }
    private func rings(_ size: CGSize) -> some View {
        let reach = (size.width * size.width + size.height * size.height).squareRoot() + 30
        return ZStack {
            spinner(reach).frame(width: size.width + 14, height: size.height + 14).clipShape(Capsule())
                .blur(radius: 12).opacity(enabled ? (hover ? 0.95 : 0.6) : 0.18)
            spinner(reach).frame(width: size.width + 3, height: size.height + 3).clipShape(Capsule())
                .opacity(enabled ? 0.95 : 0.35)
        }
        .frame(width: size.width, height: size.height)
    }
    private func spinner(_ reach: CGFloat) -> some View {
        Circle().fill(AngularGradient(gradient: Gradient(colors: Palette.spectrum), center: .center))
            .frame(width: reach, height: reach)
            .rotationEffect(.degrees(spin ? 360 : 0))
    }
}

/// A quiet glass pill for secondary actions.
struct PillButtonStyle: ButtonStyle {
    let palette: Palette
    var height: CGFloat = 40
    func makeBody(configuration: Configuration) -> some View {
        PillButton(configuration: configuration, palette: palette, height: height)
    }
}

private struct PillButton: View {
    let configuration: ButtonStyleConfiguration
    let palette: Palette
    let height: CGFloat
    @Environment(\.isEnabled) private var enabled
    private let hoverBox = State<Bool>(initialValue: false)
    private var hover: Bool { get { hoverBox.wrappedValue } nonmutating set { hoverBox.wrappedValue = newValue } }
    var body: some View {
        configuration.label
            .font(.system(size: 13, weight: .semibold))
            .foregroundColor(palette.ink)
            .padding(.horizontal, 16)
            .frame(height: height)
            .background(ZStack {
                Capsule().fill(palette.glassStrong)
                Capsule().fill(palette.ink.opacity(hover && enabled ? 0.06 : 0))
            })
            .overlay(Capsule().strokeBorder(hover && enabled ? palette.hairStrong : palette.hair, lineWidth: 1))
            .scaleEffect(configuration.isPressed ? 0.965 : 1)
            .opacity(enabled ? 1 : 0.5)
            .contentShape(Capsule())
            .onHover { hover = $0 }
    }
}

/// A round icon button used in the top bar.
struct IconButton: View {
    let palette: Palette
    let symbol: String
    let help: String
    var enabled = true
    let action: () -> Void
    private let hoverBox = State<Bool>(initialValue: false)
    private var hover: Bool { get { hoverBox.wrappedValue } nonmutating set { hoverBox.wrappedValue = newValue } }
    var body: some View {
        Button(action: action) {
            Image(systemName: symbol)
                .font(.system(size: 14, weight: .semibold))
                .foregroundColor(enabled ? (hover ? palette.pine : palette.inkSoft) : palette.faint)
                .frame(width: 38, height: 38)
                .background(Circle().fill(hover && enabled ? palette.signal.opacity(0.16) : palette.well))
                .overlay(Circle().strokeBorder(palette.wellEdge, lineWidth: 1))
                .contentShape(Circle())
        }
        .buttonStyle(PlainButtonStyle())
        .disabled(!enabled)
        .onHover { hover = $0 }
        .help(help)
        .accessibilityLabel(help)
    }
}

/// A status chip with a coloured dot.
struct StatusChip: View {
    let palette: Palette
    let status: String?
    var text: String? = nil
    private let blinkBox = State<Bool>(initialValue: false)
    private var blink: Bool { get { blinkBox.wrappedValue } nonmutating set { blinkBox.wrappedValue = newValue } }
    var body: some View {
        let value = status ?? "idle"
        return HStack(spacing: 6) {
            Circle().fill(palette.statusText(value)).frame(width: 6, height: 6)
                .opacity(value == "working" ? (blink ? 1 : 0.35) : 1)
            Text(text ?? statusTitle(value)).font(.system(size: 11.5, weight: .semibold)).lineLimit(1)
        }
        .foregroundColor(palette.statusText(value))
        .padding(.horizontal, 10).frame(height: 24)
        .background(Capsule().fill(palette.statusBackground(value)))
        .onAppear {
            guard value == "working", !calm else { return }
            withAnimation(Animation.easeInOut(duration: 0.7).repeatForever(autoreverses: true)) { blink = true }
        }
        .id(value)
    }
}

/// Small grey noise that keeps large gradients from banding.
enum Grain {
    static let image: NSImage = {
        let side = 160
        guard let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: side, pixelsHigh: side, bitsPerSample: 8,
                                         samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB,
                                         bytesPerRow: side * 4, bitsPerPixel: 32),
              let data = rep.bitmapData else { return NSImage(size: NSSize(width: 1, height: 1)) }
        var seed: UInt32 = 0x2545F491
        for index in 0..<(side * side) {
            seed = seed &* 1664525 &+ 1013904223
            let value = UInt8(truncatingIfNeeded: seed >> 24)
            data[index * 4] = value; data[index * 4 + 1] = value; data[index * 4 + 2] = value; data[index * 4 + 3] = 255
        }
        let image = NSImage(size: NSSize(width: side, height: side))
        image.addRepresentation(rep)
        return image
    }()
}

/// Appearance chosen in the app; empty follows the system.
enum Appearance {
    static let key = "NetScope.Appearance"
    static func restore() { apply(UserDefaults.standard.string(forKey: key) ?? "", animated: false) }
    static func apply(_ mode: String, animated: Bool = true) {
        UserDefaults.standard.set(mode, forKey: key)
        let target: NSAppearance? = mode == "dark" ? NSAppearance(named: .darkAqua) : mode == "light" ? NSAppearance(named: .aqua) : nil
        if animated && !calm {
            for window in NSApp.windows {
                guard let view = window.contentView else { continue }
                view.wantsLayer = true
                let fade = CATransition()
                fade.type = .fade
                fade.duration = 0.45
                fade.timingFunction = CAMediaTimingFunction(name: .easeInEaseOut)
                view.layer?.add(fade, forKey: "appearance")
            }
        }
        NSApp.appearance = target
    }
}
