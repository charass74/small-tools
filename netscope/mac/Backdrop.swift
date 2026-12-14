import AppKit
import SwiftUI

/// The sky behind every surface: four soft fields of light, a pale ribbon and fine grain.
/// The fields drift very slowly; during a run a soft surge breathes near the dial.
struct Aurora: View {
    let palette: Palette
    var surge = false
    private let aBox = State<Bool>(initialValue: false)
    private var a: Bool { get { aBox.wrappedValue } nonmutating set { aBox.wrappedValue = newValue } }
    private let bBox = State<Bool>(initialValue: false)
    private var b: Bool { get { bBox.wrappedValue } nonmutating set { bBox.wrappedValue = newValue } }
    private let cBox = State<Bool>(initialValue: false)
    private var c: Bool { get { cBox.wrappedValue } nonmutating set { cBox.wrappedValue = newValue } }
    private let dBox = State<Bool>(initialValue: false)
    private var d: Bool { get { dBox.wrappedValue } nonmutating set { dBox.wrappedValue = newValue } }
    private let swayBox = State<Bool>(initialValue: false)
    private var sway: Bool { get { swayBox.wrappedValue } nonmutating set { swayBox.wrappedValue = newValue } }
    private let pulseBox = State<Bool>(initialValue: false)
    private var pulse: Bool { get { pulseBox.wrappedValue } nonmutating set { pulseBox.wrappedValue = newValue } }
    private let surgingBox = State<Bool>(initialValue: false)
    private var surging: Bool { get { surgingBox.wrappedValue } nonmutating set { surgingBox.wrappedValue = newValue } }
    var body: some View {
        GeometryReader { geo in
            self.layers(geo.size)
        }
        .allowsHitTesting(false)
        .accessibilityHidden(true)
        .onAppear(perform: start)
        .onChange(of: surge) { on in
            if calm { surging = on } else { withAnimation(.easeInOut(duration: 1.2)) { surging = on } }
        }
    }
    private func layers(_ size: CGSize) -> some View {
        let w = size.width, h = size.height, m = max(w, h)
        return ZStack {
            LinearGradient(gradient: Gradient(colors: palette.sky), startPoint: .topLeading, endPoint: .bottomTrailing)
            field(palette.aurora[0], m * 1.05)
                .offset(x: -w * 0.36 + (a ? w * 0.08 : 0), y: -h * 0.44 + (a ? h * 0.07 : 0))
            field(palette.aurora[1], m * 0.98)
                .offset(x: w * 0.4 - (b ? w * 0.07 : 0), y: -h * 0.36 + (b ? h * 0.09 : 0))
            field(palette.aurora[2], m * 0.92)
                .offset(x: -w * 0.2 + (c ? w * 0.1 : 0), y: h * 0.5 - (c ? h * 0.07 : 0))
            field(palette.aurora[3], m * 0.98)
                .offset(x: w * 0.38 - (d ? w * 0.06 : 0), y: h * 0.46 - (d ? h * 0.08 : 0))
            ribbon(w, h)
            Circle()
                .fill(RadialGradient(gradient: Gradient(colors: [rgb(63, 214, 155, 0.34), rgb(56, 189, 248, 0.16), rgb(56, 189, 248, 0)]),
                                     center: .center, startRadius: 0, endRadius: m * 0.3))
                .frame(width: m * 0.6, height: m * 0.6)
                .offset(x: w * 0.3, y: -h * 0.22)
                .opacity(pulse ? 0.95 : 0.55)
                .opacity(surging ? 1 : 0)
            Image(nsImage: Grain.image)
                .resizable(resizingMode: .tile)
                .opacity(palette.dark ? 0.05 : 0.07)
                .blendMode(.overlay)
        }
        .frame(width: w, height: h)
        .clipped()
    }
    private func field(_ color: Color, _ size: CGFloat) -> some View {
        Circle()
            .fill(RadialGradient(gradient: Gradient(stops: [
                Gradient.Stop(color: color, location: 0),
                Gradient.Stop(color: color.opacity(0.45), location: 0.4),
                Gradient.Stop(color: color.opacity(0), location: 1)]),
                center: .center, startRadius: 0, endRadius: size / 2))
            .frame(width: size, height: size)
    }
    private func ribbon(_ w: CGFloat, _ h: CGFloat) -> some View {
        let tone = palette.ribbon
        return Rectangle()
            .fill(LinearGradient(gradient: Gradient(stops: [
                Gradient.Stop(color: tone.opacity(0), location: 0.08), Gradient.Stop(color: tone, location: 0.32),
                Gradient.Stop(color: tone.opacity(0), location: 0.52), Gradient.Stop(color: tone, location: 0.7),
                Gradient.Stop(color: tone.opacity(0), location: 0.9)]), startPoint: .leading, endPoint: .trailing))
            .mask(LinearGradient(gradient: Gradient(colors: [Color.white.opacity(0), Color.white, Color.white.opacity(0)]),
                                 startPoint: .top, endPoint: .bottom))
            .frame(width: w * 1.6, height: h * 0.36)
            .rotationEffect(.degrees(-12))
            .offset(x: sway ? w * 0.05 : -w * 0.05, y: -h * 0.14)
    }
    private func start() {
        surging = surge
        guard !calm else { return }
        withAnimation(Animation.easeInOut(duration: 46).repeatForever(autoreverses: true)) { a = true }
        withAnimation(Animation.easeInOut(duration: 54).repeatForever(autoreverses: true)) { b = true }
        withAnimation(Animation.easeInOut(duration: 62).repeatForever(autoreverses: true)) { c = true }
        withAnimation(Animation.easeInOut(duration: 70).repeatForever(autoreverses: true)) { d = true }
        withAnimation(Animation.easeInOut(duration: 40).repeatForever(autoreverses: true)) { sway = true }
        withAnimation(Animation.easeInOut(duration: 1.3).repeatForever(autoreverses: true)) { pulse = true }
    }
}
