import SwiftUI

struct DialSegment: Equatable {
    let id: String
    let group: String
    let name: String
    let status: String
}

/// The scope on the overview: one arc per check, grouped by kind, inside an aurora halo.
/// Arcs pulse while their check runs, ripple when a result lands and flash in a wave when a run completes.
struct ScopeDial: View {
    let palette: Palette
    let segments: [DialSegment]
    let running: Bool
    let completed: Bool
    let state: String
    var open: (String) -> Void = { _ in }

    private let spinBox = State<Bool>(initialValue: false)
    private var spin: Bool { get { spinBox.wrappedValue } nonmutating set { spinBox.wrappedValue = newValue } }
    private let liveBox = State<Bool>(initialValue: false)
    private var live: Bool { get { liveBox.wrappedValue } nonmutating set { liveBox.wrappedValue = newValue } }
    private let bloomBox = State<Double>(initialValue: 1)
    private var bloom: Double { get { bloomBox.wrappedValue } nonmutating set { bloomBox.wrappedValue = newValue } }
    private let seenBox = State<[String: String]>(initialValue: [:])
    private var seen: [String: String] { get { seenBox.wrappedValue } nonmutating set { seenBox.wrappedValue = newValue } }
    private let pingsBox = State<[PingMark]>(initialValue: [])
    private var pings: [PingMark] { get { pingsBox.wrappedValue } nonmutating set { pingsBox.wrappedValue = newValue } }

    static let groups: [(String, String)] = [("ip", "出口 IP"), ("dns", "DNS"), ("tcp", "TCP"), ("udp", "UDP"), ("platform", "平台")]
    private let size: CGFloat = 300
    private var radius: CGFloat { size * 0.38 }
    private var stroke: CGFloat { size * 0.03 }
    private var lens: CGFloat { radius * 0.82 }

    var body: some View {
        let geometry = layout()
        let done = segments.filter { $0.status != "working" && $0.status != "idle" }.count
        return ZStack {
            halo
            lensView
            TickRing(inner: lens + 5, outer: lens + 9, major: false).stroke(palette.hairStrong, lineWidth: 1)
            TickRing(inner: lens + 2, outer: lens + 9, major: true).stroke(palette.hairStrong, lineWidth: 1.6)
            if live {
                DialSweep(outer: radius - stroke * 1.2, inner: lens, palette: palette).transition(.opacity)
            }
            ForEach(geometry.placed, id: \.segment.id) { item in
                self.arc(item)
            }
            ForEach(geometry.labels, id: \.text) { label in
                Text(label.text)
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundColor(palette.muted)
                    .fixedSize()
                    .position(point(label.angle, radius + 25))
            }
            if live {
                DialOrbits(radius: radius).transition(.opacity)
            }
            ForEach(pings) { ping in
                PingRing(color: palette.status(ping.status)).position(point(ping.angle, radius))
            }
            Text("").modifier(DialBloom(progress: bloom, radius: radius, size: size, palette: palette))
            VStack(spacing: 5) {
                HStack(spacing: 0) {
                    CountingText(value: done, font: Font.system(size: 34, weight: .bold, design: .rounded).monospacedDigit(), color: palette.ink)
                    Text(" / \(segments.count)").font(Font.system(size: 34, weight: .bold, design: .rounded).monospacedDigit()).foregroundColor(palette.ink)
                }
                Text(state).font(.system(size: 12.5, weight: .semibold)).foregroundColor(palette.muted)
            }
            .accessibilityElement(children: .combine)
        }
        .frame(width: size, height: size)
        .onAppear(perform: start)
        .onChange(of: running) { now in
            if calm { live = now } else { withAnimation(.easeInOut(duration: 0.7)) { live = now } }
            if !now && completed && !calm {
                bloom = 0
                DispatchQueue.main.async { withAnimation(.linear(duration: 1.6)) { bloom = 1 } }
            }
        }
        .onChange(of: segments) { _ in noticeChanges() }
    }

    private var halo: some View {
        Circle()
            .stroke(AngularGradient(gradient: Gradient(colors: Palette.cool), center: .center), lineWidth: size * 0.1)
            .frame(width: size * 0.88, height: size * 0.88)
            .blur(radius: size * 0.045)
            .rotationEffect(.degrees(spin ? 360 : 0))
            .opacity(live ? 0.95 : (palette.dark ? 0.5 : 0.42))
    }
    private var lensView: some View {
        let clear = Color.white.opacity(0)
        return ZStack {
            Circle().fill(palette.shade.opacity(palette.dark ? 0.55 : 0.2))
                .frame(width: lens * 2, height: lens * 2).blur(radius: 14).offset(y: 12)
            Circle().fill(RadialGradient(gradient: Gradient(colors: palette.lens), center: UnitPoint(x: 0.5, y: 0.3), startRadius: 0, endRadius: lens * 1.1))
                .frame(width: lens * 2, height: lens * 2)
            // Two pale caustics hug the inside of the lens edge and turn with the halo.
            Circle()
                .fill(AngularGradient(gradient: Gradient(stops: [
                    Gradient.Stop(color: clear, location: 0), Gradient.Stop(color: clear, location: 0.18),
                    Gradient.Stop(color: Color.white.opacity(0.75), location: 0.25), Gradient.Stop(color: clear, location: 0.33),
                    Gradient.Stop(color: clear, location: 0.58), Gradient.Stop(color: Color.white.opacity(0.4), location: 0.66),
                    Gradient.Stop(color: clear, location: 0.74), Gradient.Stop(color: clear, location: 1)]),
                    center: .center, angle: .degrees(-70)))
                .mask(RadialGradient(gradient: Gradient(stops: [Gradient.Stop(color: clear, location: 0.8), Gradient.Stop(color: Color.white, location: 1)]),
                                     center: .center, startRadius: 0, endRadius: lens))
                .frame(width: lens * 2, height: lens * 2)
                .clipShape(Circle())
                .rotationEffect(.degrees(spin ? 360 : 0))
                .opacity(palette.dark ? 0.3 : 0.8)
            Circle().strokeBorder(palette.hair, lineWidth: 1).frame(width: lens * 2, height: lens * 2)
        }
    }
    private func arc(_ item: PlacedArc) -> some View {
        let status = item.segment.status
        let ok = status == "ok"
        let total = max(1, segments.count - 1)
        let base = ok ? palette.okRamp(Double(item.order) / Double(total)) : palette.status(status)
        let alpha: Double = status == "unknown" || status == "skipped" || status == "stopped" ? 0.75 : 1
        return ZStack {
            Text("").modifier(SegmentArc(progress: bloom, start: item.start, end: item.end, radius: radius, width: stroke,
                                         color: base, glow: palette.glow, wave: ok, order: item.order, size: size))
                .opacity(alpha)
                .modifier(Breathing(active: status == "working", phase: Double(item.order) * 0.03))
            Circle().fill(Color.white.opacity(0.001)).frame(width: 26, height: 26)
                .contentShape(Circle())
                .onTapGesture { open(item.segment.group) }
                .help(item.segment.name + "：" + statusTitle(status))
                .position(point(item.mid, radius))
        }
        .id(item.segment.id + "." + status)
    }
    private func point(_ angle: Double, _ distance: CGFloat) -> CGPoint {
        let rad = angle * .pi / 180
        return CGPoint(x: size / 2 + CGFloat(sin(rad)) * distance, y: size / 2 - CGFloat(cos(rad)) * distance)
    }
    private func layout() -> (placed: [PlacedArc], labels: [ArcLabel]) {
        let groups = ScopeDial.groups.filter { group in segments.contains { $0.group == group.0 } }
        let total = segments.count
        guard total > 0 else { return ([], []) }
        let r = Double(radius), w = Double(stroke)
        let cap = w / 2 / r * 180 / .pi, gap = 4.6, groupGap = 13.0
        let span = (360 - Double(groups.count) * groupGap - Double(total - groups.count) * gap) / Double(total)
        var angle = groupGap / 2, order = 0
        var placed = [PlacedArc](), labels = [ArcLabel]()
        for group in groups {
            let items = segments.filter { $0.group == group.0 }
            let first = angle
            for (index, item) in items.enumerated() {
                placed.append(PlacedArc(segment: item, start: angle + cap, end: angle + max(cap + 0.5, span - cap), mid: angle + span / 2, order: order))
                angle += span + (index < items.count - 1 ? gap : 0)
                order += 1
            }
            labels.append(ArcLabel(text: group.1, angle: (first + angle) / 2))
            angle += groupGap
        }
        return (placed, labels)
    }
    private func start() {
        live = running
        for segment in segments { seen[segment.id] = segment.status }
        guard !calm else { return }
        withAnimation(Animation.linear(duration: 16).repeatForever(autoreverses: false)) { spin = true }
    }
    private func noticeChanges() {
        var fresh = [PingMark]()
        for item in layout().placed {
            let before = seen[item.segment.id]
            let now = item.segment.status
            if before == "working" && now != "working" && now != "idle" { fresh.append(PingMark(angle: item.mid, status: now)) }
        }
        var map = [String: String]()
        for segment in segments { map[segment.id] = segment.status }
        seen = map
        guard !fresh.isEmpty, !calm else { return }
        pings.append(contentsOf: fresh)
        let ids = Set(fresh.map { $0.id })
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.1) { pings.removeAll { ids.contains($0.id) } }
    }
}

struct PlacedArc {
    let segment: DialSegment
    let start: Double
    let end: Double
    let mid: Double
    let order: Int
}

struct ArcLabel {
    let text: String
    let angle: Double
}

struct PingMark: Identifiable {
    let id = UUID()
    let angle: Double
    let status: String
}

extension Palette {
    /// Passing checks shade from mint to deep green around the dial.
    func okRamp(_ t: Double) -> Color {
        let from: [Double] = dark ? [124, 242, 195] : [63, 214, 155]
        let to: [Double] = dark ? [61, 214, 154] : [23, 166, 115]
        let k = clamp01(t)
        return rgb(from[0] + (to[0] - from[0]) * k, from[1] + (to[1] - from[1]) * k, from[2] + (to[2] - from[2]) * k)
    }
}

/// Fades a view in and out while `active`. Each view runs its own loop, so views created mid-run pulse too.
struct Breathing: ViewModifier {
    let active: Bool
    var phase: Double = 0
    private let onBox = State<Bool>(initialValue: false)
    private var on: Bool { get { onBox.wrappedValue } nonmutating set { onBox.wrappedValue = newValue } }
    func body(content: Content) -> some View {
        content
            .opacity(active ? (on ? 0.85 : 0.35) : 1)
            .onAppear {
                guard active, !calm else { return }
                withAnimation(Animation.easeInOut(duration: 0.62).repeatForever(autoreverses: true).delay(phase)) { on = true }
            }
    }
}

struct TickRing: Shape {
    var inner: CGFloat
    var outer: CGFloat
    var major: Bool
    func path(in rect: CGRect) -> Path {
        var path = Path()
        let c = CGPoint(x: rect.midX, y: rect.midY)
        for degree in stride(from: 0, to: 360, by: 6) where (degree % 30 == 0) == major {
            let a = Double(degree - 90) * .pi / 180
            path.move(to: CGPoint(x: c.x + CGFloat(cos(a)) * inner, y: c.y + CGFloat(sin(a)) * inner))
            path.addLine(to: CGPoint(x: c.x + CGFloat(cos(a)) * outer, y: c.y + CGFloat(sin(a)) * outer))
        }
        return path
    }
}

/// One check's arc. During the completion wave it swells and brightens, one arc after another.
private struct SegmentArc: AnimatableModifier {
    var progress: Double
    let start: Double
    let end: Double
    let radius: CGFloat
    let width: CGFloat
    let color: Color
    let glow: Color
    let wave: Bool
    let order: Int
    let size: CGFloat
    var animatableData: Double {
        get { progress }
        set { progress = newValue }
    }
    func body(content: Content) -> some View {
        var bump = 0.0
        if wave && progress < 1 {
            let t = (progress * 1.6 - Double(order) * 0.045) / 0.9
            if t > 0 && t < 1 { bump = t < 0.35 ? t / 0.35 : 1 - (t - 0.35) / 0.65 }
        }
        let style = StrokeStyle(lineWidth: width * CGFloat(1 + bump * 0.6), lineCap: .round)
        return ZStack {
            ArcShape(start: start, end: end, radius: radius).stroke(color, style: style)
            ArcShape(start: start, end: end, radius: radius).stroke(glow, style: style).opacity(bump * 0.7)
        }
        .frame(width: size, height: size)
    }
}

/// Burst of light and a closing ring that mark a completed run.
private struct DialBloom: AnimatableModifier {
    var progress: Double
    let radius: CGFloat
    let size: CGFloat
    let palette: Palette
    var animatableData: Double {
        get { progress }
        set { progress = newValue }
    }
    func body(content: Content) -> some View {
        let t = min(1, progress * 1.6 / 1.5)
        let active = progress < 1
        let burstAlpha = !active ? 0 : (t < 0.22 ? t / 0.22 : 1 - (t - 0.22) / 0.78)
        let ringAlpha = !active ? 0 : (t < 0.6 ? 1 : 1 - (t - 0.6) / 0.4)
        let reach = size * 0.36 / 0.7
        return ZStack {
            Circle()
                .fill(RadialGradient(gradient: Gradient(stops: [
                    Gradient.Stop(color: rgb(124, 242, 195, 0.7), location: 0),
                    Gradient.Stop(color: rgb(56, 189, 248, 0.28), location: 0.6),
                    Gradient.Stop(color: rgb(56, 189, 248, 0), location: 1)]), center: .center, startRadius: 0, endRadius: reach * 0.7))
                .frame(width: reach * 1.4, height: reach * 1.4)
                .scaleEffect(CGFloat(0.55 + 1.3 * easeOut(t)))
                .opacity(max(0, burstAlpha))
            ArcShape(start: 0, end: 360 * min(1, t / 0.6), radius: radius + 9)
                .stroke(palette.glow, style: StrokeStyle(lineWidth: 2.5, lineCap: .round))
                .opacity(max(0, ringAlpha))
        }
        .frame(width: size, height: size)
        .allowsHitTesting(false)
    }
}

private struct DialSweep: View {
    let outer: CGFloat
    let inner: CGFloat
    let palette: Palette
    private let turnBox = State<Bool>(initialValue: false)
    private var turn: Bool { get { turnBox.wrappedValue } nonmutating set { turnBox.wrappedValue = newValue } }
    var body: some View {
        let tone: Color = palette.signal
        let stops: [Gradient.Stop] = [
            Gradient.Stop(color: tone.opacity(0), location: 0), Gradient.Stop(color: tone.opacity(0), location: 0.68),
            Gradient.Stop(color: tone.opacity(0.03), location: 0.7), Gradient.Stop(color: tone.opacity(0.42), location: 1)]
        let fill = AngularGradient(gradient: Gradient(stops: stops), center: .center)
        let band: CGFloat = outer - inner
        let ring = Circle().stroke(Color.white, lineWidth: band).frame(width: outer + inner, height: outer + inner)
        let angle: Double = turn ? 360 : 0
        return Circle()
            .fill(fill)
            .frame(width: outer * 2, height: outer * 2)
            .mask(ring)
            .rotationEffect(.degrees(angle))
            .allowsHitTesting(false)
            .onAppear(perform: start)
    }
    private func start() {
        guard !calm else { return }
        withAnimation(Animation.linear(duration: 2.6).repeatForever(autoreverses: false)) { turn = true }
    }
}

/// Two pairs of sparks circle the dial while a run is in progress.
private struct DialOrbits: View {
    let radius: CGFloat
    private let firstBox = State<Bool>(initialValue: false)
    private var first: Bool { get { firstBox.wrappedValue } nonmutating set { firstBox.wrappedValue = newValue } }
    private let secondBox = State<Bool>(initialValue: false)
    private var second: Bool { get { secondBox.wrappedValue } nonmutating set { secondBox.wrappedValue = newValue } }
    var body: some View {
        let tail = AngularGradient(gradient: Gradient(colors: [Color.white.opacity(0), Color.white.opacity(0.8)]), center: .center,
                                   startAngle: .degrees(0.92 * 360), endAngle: .degrees(360))
        return ZStack {
            ZStack {
                Circle().trim(from: 0.92, to: 1).stroke(tail, style: StrokeStyle(lineWidth: 3, lineCap: .round))
                    .frame(width: radius * 2, height: radius * 2)
                    .rotationEffect(.degrees(-90))
                spark(7, rgb(63, 214, 155), rgb(56, 189, 248)).offset(y: -radius)
                spark(5, rgb(167, 139, 250), rgb(167, 139, 250)).offset(y: radius)
            }
            .rotationEffect(.degrees(first ? 360 : 0))
            ZStack {
                spark(6, rgb(56, 189, 248), rgb(63, 214, 155)).offset(y: -radius * 1.1)
                spark(4.5, rgb(192, 132, 252), rgb(167, 139, 250)).offset(y: radius * 1.1)
            }
            .rotationEffect(.degrees(second ? -360 : 0))
        }
        .allowsHitTesting(false)
        .onAppear {
            guard !calm else { return }
            withAnimation(Animation.linear(duration: 2.8).repeatForever(autoreverses: false)) { first = true }
            withAnimation(Animation.linear(duration: 4.6).repeatForever(autoreverses: false)) { second = true }
        }
    }
    private func spark(_ diameter: CGFloat, _ inner: Color, _ outer: Color) -> some View {
        Circle().fill(Color.white).frame(width: diameter, height: diameter)
            .shadow(color: inner.opacity(0.95), radius: diameter * 0.9)
            .shadow(color: outer.opacity(0.45), radius: diameter * 2.2)
    }
}

private struct PingRing: View {
    let color: Color
    private let growBox = State<Bool>(initialValue: false)
    private var grow: Bool { get { growBox.wrappedValue } nonmutating set { growBox.wrappedValue = newValue } }
    var body: some View {
        Circle().stroke(color, lineWidth: 2)
            .frame(width: 14, height: 14)
            .scaleEffect(grow ? 3.4 : 0.6)
            .opacity(grow ? 0 : 0.95)
            .allowsHitTesting(false)
            .onAppear { withAnimation(.easeOut(duration: 0.95)) { grow = true } }
    }
}

/// The score ring: a 270° arc that sweeps to the score, inside a soft halo.
struct ScoreGauge: View {
    let palette: Palette
    let score: Score?
    let working: Bool
    private let valueBox = State<Double>(initialValue: 0)
    private var value: Double { get { valueBox.wrappedValue } nonmutating set { valueBox.wrappedValue = newValue } }
    private let spinBox = State<Bool>(initialValue: false)
    private var spin: Bool { get { spinBox.wrappedValue } nonmutating set { spinBox.wrappedValue = newValue } }
    var body: some View {
        let radius: CGFloat = 82
        let tone = scoreTone
        let style = StrokeStyle(lineWidth: 12, lineCap: .round)
        return ZStack {
            Circle()
                .stroke(AngularGradient(gradient: Gradient(colors: Palette.cool), center: .center, angle: .degrees(120)), lineWidth: 26)
                .frame(width: radius * 2.2, height: radius * 2.2)
                .blur(radius: 16)
                .opacity(palette.dark ? 0.45 : 0.4)
                .rotationEffect(.degrees(spin ? 360 : 0))
            ArcShape(start: -135, end: 135, radius: radius).stroke(palette.track, style: style)
            if let s = score, s.value == nil, s.known > 0 {
                ArcShape(start: -135 + 270 * Double(s.low) / 100, end: -135 + 270 * Double(s.high) / 100, radius: radius)
                    .stroke(tone.opacity(0.28), style: style)
            }
            ArcShape(start: -135, end: -135 + 270 * value / 100, radius: radius)
                .stroke(AngularGradient(gradient: Gradient(colors: [palette.glow, tone]), center: .center,
                                        startAngle: .degrees(-225), endAngle: .degrees(45)), style: style)
                .shadow(color: tone.opacity(0.45), radius: 8)
            VStack(spacing: 3) {
                Text("出口参考分").font(.system(size: 11.5, weight: .semibold)).foregroundColor(palette.muted)
                Text(score?.display ?? "—").font(Font.system(size: 44, weight: .bold, design: .rounded).monospacedDigit())
                    .foregroundColor(palette.ink).lineLimit(1).minimumScaleFactor(0.55)
                Text(caption).font(.system(size: 11)).foregroundColor(palette.muted).lineLimit(1)
            }
            .frame(width: radius * 1.5)
        }
        .frame(width: 200, height: 200)
        .onAppear {
            update()
            guard !calm else { return }
            withAnimation(Animation.linear(duration: 18).repeatForever(autoreverses: false)) { spin = true }
        }
        .onChange(of: target) { _ in update() }
    }
    private var target: Int { score?.value ?? score?.low ?? 0 }
    private var caption: String {
        if let s = score { return "已核验 \(s.known)/100 权重" }
        return working ? "正在交叉核验" : "等待评分资料"
    }
    private var scoreTone: Color {
        guard let s = score, s.known > 0 else { return palette.slate }
        let v = s.value ?? s.low
        return v >= 80 ? palette.signal : v >= 60 ? palette.amber : palette.coral
    }
    private func update() {
        let goal = Double(target)
        if calm { value = goal } else { withAnimation(.easeOut(duration: 1.1)) { value = goal } }
    }
}
