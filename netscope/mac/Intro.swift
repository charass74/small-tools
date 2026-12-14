import SwiftUI

/// Where the top bar's logo sits, so the intro tile can land exactly on it.
struct LogoAnchorKey: PreferenceKey {
    static let defaultValue: Anchor<CGRect>? = nil
    static func reduce(value: inout Anchor<CGRect>?, nextValue: () -> Anchor<CGRect>?) { value = value ?? nextValue() }
}

/// Startup sequence drawn over the dashboard. Light streaks rush to the centre, the tile flashes in and traces
/// its pulse, rings and the name rise, then an iris opens from the tile onto the dashboard while the tile
/// flies into the logo slot. The whole sequence is a function of one animated clock.
struct IntroOverlay: View {
    let palette: Palette
    let target: CGRect
    let reveal: () -> Void
    let finish: () -> Void
    private let timeBox = State<Double>(initialValue: 0)
    private var time: Double { get { timeBox.wrappedValue } nonmutating set { timeBox.wrappedValue = newValue } }
    static let handoff = 2.05
    static let length = 3.15
    var body: some View {
        GeometryReader { geo in
            Color.clear.modifier(IntroFrame(time: time, size: geo.size, target: target, palette: palette))
        }
        .allowsHitTesting(time < IntroOverlay.handoff + 0.3)
        .accessibilityHidden(true)
        .onAppear {
            withAnimation(.linear(duration: IntroOverlay.length)) { time = IntroOverlay.length }
            DispatchQueue.main.asyncAfter(deadline: .now() + IntroOverlay.handoff) { reveal() }
            DispatchQueue.main.asyncAfter(deadline: .now() + IntroOverlay.length + 0.05) { finish() }
        }
    }
}

private struct IntroFrame: AnimatableModifier {
    var time: Double
    let size: CGSize
    let target: CGRect
    let palette: Palette
    var animatableData: Double {
        get { time }
        set { time = newValue }
    }
    static let rays: [Double] = [-154, -112, -66, -22, 24, 68, 112, 156]

    func body(content: Content) -> some View {
        let t = time
        let center = CGPoint(x: size.width / 2, y: size.height * 0.45)
        var far: CGFloat = 0
        for corner in [CGPoint.zero, CGPoint(x: size.width, y: 0), CGPoint(x: 0, y: size.height), CGPoint(x: size.width, y: size.height)] {
            far = max(far, hypot(corner.x - center.x, corner.y - center.y))
        }
        let since: Double = t - IntroOverlay.handoff
        let iris: Double = clamp01(since / 1.0)
        let open: CGFloat = iris <= 0 ? 0 : (far + 30) * CGFloat(easeInOut(iris))
        let flight: Double = clamp01(since / 0.74)
        return ZStack {
            stage(t, center, far)
                .mask(IrisHole(center: center, radius: open).fill(Color.white, style: FillStyle(eoFill: true)))
            rim(center, open, iris)
            tiles(t, center, flight)
        }
        .frame(width: size.width, height: size.height)
    }

    private func stage(_ t: Double, _ c: CGPoint, _ far: CGFloat) -> some View {
        let pop: Double = easeOut((t - 0.42) / 0.62)
        let flash: Double = clamp01((t - 0.44) / 0.5)
        let shock: Double = clamp01((t - 0.45) / 0.55)
        let shockRadius: CGFloat = 30 + 420 * CGFloat(1 - pow(1 - shock, 2.4))
        let flashScale: CGFloat = CGFloat(0.3 + 1.7 * easeOut(flash))
        let flashAlpha: Double = flash > 0 && flash < 1 ? pow(1 - flash, 1.4) : 0
        let shockAlpha: Double = shock > 0 && shock < 1 ? (1 - shock) * 0.75 : 0
        let letters: [Character] = Array("NetScope")
        let subtitle: Double = easeOut((t - 1.45) / 0.5)
        let halo: Color = palette.dark ? rgb(61, 214, 154, 0.42) : rgb(255, 255, 255, 0.9)
        let flare: Color = palette.dark ? rgb(235, 255, 248) : rgb(150, 236, 206)
        let ring: Color = palette.dark ? rgb(220, 255, 240) : palette.signal
        return ZStack {
            Aurora(palette: palette)
            Circle()
                .fill(RadialGradient(gradient: Gradient(colors: [halo, rgb(255, 255, 255, 0)]),
                                     center: .center, startRadius: 0, endRadius: 200))
                .frame(width: 400, height: 400)
                .scaleEffect(CGFloat(0.55 + 0.45 * pop))
                .opacity(pop)
                .position(c)
            ForEach(0..<3, id: \.self) { ring in
                self.ripple(t, c, ring)
            }
            HStack(spacing: 0) {
                ForEach(0..<letters.count, id: \.self) { i in
                    self.letter(letters[i], t, i)
                }
            }
            .position(x: c.x, y: c.y + 100)
            Text("正在准备网络体检")
                .font(.system(size: 13.5))
                .foregroundColor(palette.muted)
                .opacity(subtitle)
                .position(x: c.x, y: c.y + 144 + CGFloat(1 - subtitle) * 8)
            ForEach(0..<IntroFrame.rays.count, id: \.self) { i in
                self.streak(i, t, c, far)
            }
            Circle()
                .fill(RadialGradient(gradient: Gradient(colors: [flare, rgb(235, 255, 248, 0)]),
                                     center: .center, startRadius: 0, endRadius: 135))
                .frame(width: 270, height: 270)
                .scaleEffect(flashScale)
                .opacity(flashAlpha)
                .position(c)
            Circle()
                .stroke(ring, lineWidth: 1.8)
                .frame(width: shockRadius * 2, height: shockRadius * 2)
                .opacity(shockAlpha)
                .position(c)
        }
        .frame(width: size.width, height: size.height)
    }

    private func ripple(_ t: Double, _ c: CGPoint, _ index: Int) -> some View {
        let p: Double = clamp01((t - 1.0 - Double(index) * 0.18) / 1.6)
        let radius: CGFloat = 52 * CGFloat(0.92 + (3.6 - 0.92) * (1 - pow(1 - p, 2.2)))
        let alpha: Double = p <= 0 || p >= 1 ? 0 : (p < 0.14 ? p / 0.14 : 1 - (p - 0.14) / 0.86)
        return Circle()
            .stroke(palette.signal.opacity(palette.dark ? 0.66 : 0.6), lineWidth: 1.6)
            .frame(width: radius * 2, height: radius * 2)
            .opacity(alpha)
            .position(c)
    }

    private func letter(_ character: Character, _ t: Double, _ index: Int) -> some View {
        let p: Double = easeOut((t - 1.02 - Double(index) * 0.05) / 0.6)
        return Text(String(character))
            .font(.system(size: 34, weight: .bold, design: .rounded))
            .foregroundColor(palette.ink)
            .opacity(p)
            .offset(y: CGFloat(1 - p) * 14)
    }

    private func streak(_ index: Int, _ t: Double, _ c: CGPoint, _ far: CGFloat) -> some View {
        let p: Double = clamp01((t - 0.03 - Double(index) * 0.028) / 0.42)
        let reach: CGFloat = far * 0.95
        let head: CGFloat = reach * CGFloat(1 - pow(p, 1.55))
        let length: CGFloat = min(280, reach * 0.5) * CGFloat(1 - p * 0.55)
        let angle: Double = IntroFrame.rays[index] * Double.pi / 180
        let direction = CGPoint(x: CGFloat(cos(angle)), y: CGFloat(sin(angle)))
        let headPoint = CGPoint(x: c.x + direction.x * head, y: c.y + direction.y * head)
        let tailPoint = CGPoint(x: c.x + direction.x * (head + length), y: c.y + direction.y * (head + length))
        let alpha: Double = p <= 0 || p >= 1 ? 0 : sin(Double.pi * min(1, p * 1.1))
        let colors: [Color] = palette.dark ? [rgb(124, 242, 195), rgb(167, 139, 250), rgb(56, 189, 248)] : [rgb(23, 166, 115), rgb(124, 92, 240), rgb(14, 150, 215)]
        let tone = colors[index % colors.count]
        let width: CGFloat = index % 2 == 0 ? 3 : 2.2
        let gradient = LinearGradient(gradient: Gradient(colors: [tone.opacity(0), tone]),
                                      startPoint: UnitPoint(x: tailPoint.x / max(1, size.width), y: tailPoint.y / max(1, size.height)),
                                      endPoint: UnitPoint(x: headPoint.x / max(1, size.width), y: headPoint.y / max(1, size.height)))
        let line = Path { path in
            path.move(to: tailPoint)
            path.addLine(to: headPoint)
        }
        return ZStack {
            line.stroke(gradient, style: StrokeStyle(lineWidth: 10, lineCap: .round)).opacity(palette.dark ? 0.16 : 0.22)
            line.stroke(gradient, style: StrokeStyle(lineWidth: width, lineCap: .round))
            Circle().fill(Color.white).frame(width: width * 1.6, height: width * 1.6).position(headPoint)
        }
        .frame(width: size.width, height: size.height)
        .opacity(alpha)
    }

    /// The glowing edge of the opening iris, drawn as a few stacked strokes instead of a costly blur.
    private func rim(_ c: CGPoint, _ open: CGFloat, _ iris: Double) -> some View {
        let fade: Double = iris <= 0 || iris >= 1 ? 0 : min(1, iris * 8) * (1 - clamp01((iris - 0.66) / 0.34))
        let gradient = AngularGradient(gradient: Gradient(colors: Palette.cool), center: .center, angle: .degrees(iris * 144))
        let widths: [CGFloat] = [28, 15, 6.5, 2.4]
        let alphas: [Double] = [0.07, 0.15, 0.4, 0.95]
        return ZStack {
            ForEach(0..<widths.count, id: \.self) { i in
                Circle().stroke(gradient, lineWidth: widths[i]).opacity(alphas[i])
            }
            Circle().stroke(Color.white.opacity(0.45), lineWidth: 1.2)
        }
        .frame(width: max(1, open * 2), height: max(1, open * 2))
        .position(c)
        .opacity(fade)
        .allowsHitTesting(false)
    }

    private func tiles(_ t: Double, _ c: CGPoint, _ flight: Double) -> some View {
        let pop: Double = clamp01((t - 0.42) / 0.62)
        let trace: CGFloat = CGFloat(easeInOut((t - 0.64) / 0.85))
        let alpha: Double = min(1, pop * 2.4)
        return ZStack {
            if flight > 0 && flight < 1 && !target.isEmpty {
                ForEach(1..<4, id: \.self) { i in
                    self.tile(at: max(0, flight - Double(i) * 0.028), c, pop, 1)
                        .opacity(alpha * (0.26 - Double(i) * 0.065))
                }
            }
            tile(at: flight, c, pop, trace).opacity(alpha)
        }
        .frame(width: size.width, height: size.height)
        .opacity(pop > 0 ? 1 : 0)
    }

    private func tile(at flight: Double, _ c: CGPoint, _ pop: Double, _ trace: CGFloat) -> some View {
        var side: CGFloat = 104 * CGFloat(0.62 + 0.38 * springOut(pop))
        var spot = c
        if flight > 0 && !target.isEmpty {
            let k = CGFloat(easeInOut(flight))
            spot = CGPoint(x: c.x + (target.midX - c.x) * k, y: c.y + (target.midY - c.y) * k)
            side += (target.width - side) * k
        }
        return LogoTile(size: max(4, side), trace: trace, glow: 1 - flight).position(spot)
    }
}
