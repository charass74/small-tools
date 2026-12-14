import AppKit
import SwiftUI

enum Page: String, CaseIterable {
    case overview = "网络概览", score = "IP 评分", cities = "城市延迟", checks = "检测明细"
    var symbol: String {
        switch self {
        case .overview: return "scope"
        case .score: return "shield.lefthalf.fill"
        case .cities: return "waveform.path.ecg"
        case .checks: return "list.bullet.rectangle"
        }
    }
}

private func dnsTitle(_ dns: DNSState?) -> String {
    switch dns?.state {
    case "inside": return "样本均在预期范围"
    case "outside": return "存在范围外样本"
    case "observed": return "已观察到解析器"
    case "empty": return "暂无有效样本"
    default: return "等待采样"
    }
}

private func platformAdvice(_ rows: [SiteResult]) -> String {
    let phases = Set(rows.compactMap(\.phase))
    if phases.contains("denied") || phases.contains("challenge") { return "入口拒绝了请求或要求验证，可到官方页面核对。" }
    if phases.contains("policy") { return "入口返回地区或法律限制提示。" }
    if phases.contains("limited") { return "本次请求被限流，可稍后复测。" }
    if phases.contains("login") || phases.contains("login_page") { return "可以访问登录入口，账号资格需在平台内确认。" }
    if phases.contains("page") { return "网页入口可访问，登录、视频播放仍需在 App 内确认。" }
    if rows.isEmpty { return "开始体检后检查官方网页入口。" }
    return rows.contains { $0.status != "working" } ? "当前样本还无法确认入口是否可用。" : "正在访问官方网页入口。"
}

private func combinedStatus(_ rows: [SiteResult]) -> String {
    if rows.isEmpty { return "idle" }
    if rows.contains(where: { $0.status == "working" }) { return "working" }
    if rows.allSatisfy({ $0.status == "ok" }) { return "ok" }
    if rows.contains(where: { $0.status == "ok" || $0.status == "partial" }) { return "partial" }
    if rows.contains(where: { $0.status == "fail" }) { return "fail" }
    return "unknown"
}

private func httpLabel(_ row: SiteResult?) -> String {
    guard let row = row else { return "待检测" }
    return row.value + (row.http.map { " · HTTP \($0)" } ?? "")
}

/// Asks before handing the exit address to the public Globalping network.
private func confirmRemote(_ ip: String) -> Bool {
    let alert = NSAlert()
    alert.messageText = "提交出口 IP 给 Globalping？"
    alert.informativeText = "五座城市的公共探针会向 \(ip) 发送 ICMP，测量记录可以被公开查询。"
    alert.alertStyle = .informational
    alert.addButton(withTitle: "提交并回测")
    alert.addButton(withTitle: "取消")
    return alert.runModal() == .alertFirstButtonReturn
}

extension ClientModel {
    var running: Bool { scan?.running == true }
    var retryAvailable: Bool {
        guard let scan = scan, !scan.running, !scan.cancelled else { return false }
        return (snapshot?.sites ?? []).contains { $0.count > 1 && $0[1] == "ip" && ["fail", "unknown"].contains(scan.rows[$0[0]]?.status ?? "") }
    }
    func status(of key: String) -> String {
        guard let scan = scan else { return "idle" }
        return scan.rows[key]?.status ?? (scan.running ? "working" : "idle")
    }
    func sites(in group: String) -> [[String]] {
        (snapshot?.sites ?? []).filter { $0.count > 4 && $0[1] == group }
    }
    func go(_ page: Page) {
        if calm { self.page = page } else { withAnimation(.spring(response: 0.42, dampingFraction: 0.84)) { self.page = page } }
    }
}

// MARK: - Dashboard

struct Dashboard: View {
    @ObservedObject var model: ClientModel
    @Environment(\.colorScheme) private var scheme
    private let introBox: State<Bool>
    private let enteredBox: State<Bool>
    private var intro: Bool { get { introBox.wrappedValue } nonmutating set { introBox.wrappedValue = newValue } }
    private var entered: Bool { get { enteredBox.wrappedValue } nonmutating set { enteredBox.wrappedValue = newValue } }
    private let landedBox = State<Bool>(initialValue: false)
    private var landed: Bool { get { landedBox.wrappedValue } nonmutating set { landedBox.wrappedValue = newValue } }

    init(model: ClientModel, intro: Bool = false) {
        self.model = model
        let play = intro && !calm
        introBox = State(initialValue: play)
        enteredBox = State(initialValue: !play)
    }

    var body: some View {
        let palette = Palette.of(scheme)
        return ZStack(alignment: .top) {
            Aurora(palette: palette, surge: model.running)
            HStack(alignment: .center, spacing: 0) {
                Rail(model: model, palette: palette)
                    .padding(.leading, 16)
                    .entrance(entered, 0)
                ScrollView(.vertical, showsIndicators: true) {
                    PageBody(model: model, palette: palette, shown: entered)
                        .padding(.top, 88).padding(.bottom, 30).padding(.leading, 18).padding(.trailing, 24)
                        .frame(maxWidth: 1260)
                        .frame(maxWidth: .infinity)
                }
                .id(model.page)
            }
            TopBar(model: model, palette: palette, logoVisible: !intro, landed: landed)
                .padding(.top, 12).padding(.leading, 84).padding(.trailing, 16)
            Toast(model: model, palette: palette)
        }
        // The window's title bar is transparent; the dashboard runs underneath it.
        .ignoresSafeArea()
        .overlayPreferenceValue(LogoAnchorKey.self) { anchor in
            GeometryReader { proxy in
                if intro {
                    IntroOverlay(palette: palette, target: anchor.map { proxy[$0] } ?? .zero,
                                 reveal: { entered = true }, finish: { intro = false; landed = true })
                }
            }
        }
        .frame(minWidth: 900, minHeight: 600)
        .accentColor(palette.pine)
    }
}

private struct PageBody: View {
    @ObservedObject var model: ClientModel
    let palette: Palette
    let shown: Bool
    var body: some View {
        switch model.page {
        case .overview: OverviewPage(model: model, palette: palette, shown: shown)
        case .score: ScorePage(model: model, palette: palette, shown: shown)
        case .cities: CityPage(model: model, palette: palette, shown: shown)
        case .checks: ChecksPage(model: model, palette: palette, shown: shown)
        }
    }
}

// MARK: - Chrome

private struct TopBar: View {
    @ObservedObject var model: ClientModel
    let palette: Palette
    let logoVisible: Bool
    let landed: Bool
    private let landBox = State<Bool>(initialValue: false)
    private var land: Bool { get { landBox.wrappedValue } nonmutating set { landBox.wrappedValue = newValue } }
    var body: some View {
        HStack(spacing: 12) {
            HStack(spacing: 11) {
                LogoTile(size: 34, glow: land ? 1 : 0)
                    .scaleEffect(land ? 1.1 : 1)
                    .opacity(logoVisible ? 1 : 0)
                    .anchorPreference(key: LogoAnchorKey.self, value: .bounds) { $0 }
                Text("NetScope").font(.system(size: 19, weight: .bold, design: .rounded)).foregroundColor(palette.ink).fixedSize()
                Rectangle().fill(palette.hairStrong).frame(width: 1, height: 18)
                Text("网络体检").font(.system(size: 13)).foregroundColor(palette.muted).fixedSize()
            }
            .layoutPriority(1)
            Spacer(minLength: 10)
            StatusCapsule(model: model, palette: palette).frame(maxWidth: 440)
            Spacer(minLength: 10)
            AppearanceSwitch(palette: palette)
            IconButton(palette: palette, symbol: "doc.on.doc", help: "复制摘要", enabled: model.canExport, action: model.copyReport)
            IconButton(palette: palette, symbol: "square.and.arrow.up", help: "导出报告（⌘S）", enabled: model.canExport, action: model.export)
        }
        .padding(.leading, 12).padding(.trailing, 11)
        .frame(height: 60)
        .background(ZStack {
            FrostedGlass(radius: 30)
            GlassBackground(palette: palette, radius: 30, lift: 0.8)
        })
        .overlay(GlassEdge(palette: palette, radius: 30))
        .onChange(of: landed) { on in
            guard on, !calm else { return }
            withAnimation(.spring(response: 0.3, dampingFraction: 0.5)) { land = true }
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.4) { withAnimation(.easeOut(duration: 0.55)) { land = false } }
        }
    }
}

private struct StatusCapsule: View {
    @ObservedObject var model: ClientModel
    let palette: Palette
    private let progressBox = State<CGFloat>(initialValue: 0)
    private var progress: CGFloat { get { progressBox.wrappedValue } nonmutating set { progressBox.wrappedValue = newValue } }
    var body: some View {
        HStack(spacing: 10) {
            Orb(mode: orbMode).id(orbMode)
            Text(stageText).font(.system(size: 13, weight: .medium)).foregroundColor(palette.inkSoft).lineLimit(1)
            Spacer(minLength: 0)
        }
        .padding(.leading, 7).padding(.trailing, 14)
        .frame(height: 40)
        .background(Capsule().fill(palette.well))
        .overlay(Capsule().strokeBorder(palette.wellEdge, lineWidth: 1))
        .overlay(GeometryReader { geo in
            Capsule()
                .fill(LinearGradient(gradient: Gradient(colors: [palette.glow, palette.signal]), startPoint: .leading, endPoint: .trailing))
                .frame(width: max(0, (geo.size.width - 36) * progress), height: 2)
                .offset(x: 18, y: geo.size.height - 3)
                .opacity(progress > 0 ? 1 : 0)
        })
        .onAppear { progress = CGFloat(fraction) }
        .onChange(of: fraction) { value in
            if calm { progress = CGFloat(value) } else { withAnimation(.easeOut(duration: 0.5)) { progress = CGFloat(value) } }
        }
        .accessibilityElement(children: .combine)
    }
    private var fraction: Double {
        guard let scan = model.scan, !scan.rows.isEmpty else { return 0 }
        return Double(scan.rows.values.filter { $0.status != "working" }.count) / Double(scan.rows.count)
    }
    private var orbMode: String {
        if !model.online { return "idle" }
        if model.active { return "run" }
        guard let scan = model.scan else { return "idle" }
        return scan.rows.values.contains { $0.status == "fail" } ? "warn" : "done"
    }
    private var stageText: String {
        if !model.online { return model.message.isEmpty ? "正在连接诊断引擎" : "诊断引擎未连接" }
        if let scan = model.scan, scan.running {
            return "正在检测 · \(scan.rows.values.filter { $0.status != "working" }.count) / \(scan.rows.count)"
        }
        if model.scan?.profiling == true { return "正在分析出口 " + model.currentIP }
        if model.cityBusy("local") { return "正在测量本机到城市的延迟" }
        if model.cityBusy("remote") { return "城市探针正在回测 " + model.currentIP }
        guard let scan = model.scan else { return "就绪 · 点「开始体检」检查当前网络" }
        return (scan.cancelled ? "体检已停止" : "体检完成") + " · " + observedTime(scan.ended)
    }
}

private struct AppearanceSwitch: View {
    let palette: Palette
    @Namespace private var space
    var body: some View {
        HStack(spacing: 0) {
            option("浅色", "sun.max.fill", dark: false)
            option("深色", "moon.fill", dark: true)
        }
        .padding(4)
        .background(Capsule().fill(palette.well))
        .overlay(Capsule().strokeBorder(palette.wellEdge, lineWidth: 1))
    }
    private func option(_ title: String, _ symbol: String, dark: Bool) -> some View {
        let on = palette.dark == dark
        return Button(action: { Appearance.apply(dark ? "dark" : "light") }) {
            HStack(spacing: 5) {
                Image(systemName: symbol).font(.system(size: 11, weight: .semibold))
                Text(title).font(.system(size: 12.5, weight: .semibold))
            }
            .foregroundColor(on ? palette.ink : palette.muted)
            .padding(.horizontal, 12)
            .frame(height: 30)
            .background(ZStack {
                if on {
                    Capsule().fill(palette.glassStrong)
                        .overlay(Capsule().strokeBorder(palette.hair, lineWidth: 1))
                        .matchedGeometryEffect(id: "appearance", in: space)
                }
            })
            .contentShape(Capsule())
        }
        .buttonStyle(PlainButtonStyle())
        .help(dark ? "深色外观" : "浅色外观")
    }
}

private struct Rail: View {
    @ObservedObject var model: ClientModel
    let palette: Palette
    @Namespace private var space
    var body: some View {
        VStack(spacing: 6) {
            ForEach(Page.allCases, id: \.self) { item in
                self.button(item)
            }
        }
        .padding(7)
        .glass(palette, radius: 30)
    }
    private func button(_ item: Page) -> some View {
        let on = model.page == item
        return Button(action: { model.go(item) }) {
            ZStack {
                if on {
                    RoundedRectangle(cornerRadius: 17, style: .continuous)
                        .fill(palette.glassStrong)
                        .overlay(RoundedRectangle(cornerRadius: 17, style: .continuous).strokeBorder(palette.hair, lineWidth: 1))
                        .shadow(color: palette.shade.opacity(palette.dark ? 0.35 : 0.1), radius: 6, x: 0, y: 3)
                        .matchedGeometryEffect(id: "rail", in: space)
                }
                Image(systemName: item.symbol)
                    .font(.system(size: 16, weight: .semibold))
                    .foregroundColor(on ? palette.pine : palette.muted)
            }
            .frame(width: 46, height: 46)
            .contentShape(Rectangle())
        }
        .buttonStyle(PlainButtonStyle())
        .help(item.rawValue)
        .accessibilityLabel(item.rawValue)
    }
}

private struct Toast: View {
    @ObservedObject var model: ClientModel
    let palette: Palette
    var body: some View {
        VStack {
            Spacer()
            if !model.message.isEmpty {
                HStack(spacing: 10) {
                    Image(systemName: model.online ? "checkmark.circle.fill" : "exclamationmark.triangle.fill")
                        .font(.system(size: 14, weight: .semibold))
                        .foregroundColor(model.online ? palette.signal : palette.amber)
                    Text(model.message).font(.system(size: 13, weight: .semibold)).foregroundColor(palette.ink).lineLimit(2)
                    if !model.online {
                        Button("重新连接") { model.connect() }.buttonStyle(PillButtonStyle(palette: palette, height: 30))
                    }
                }
                .padding(.horizontal, 18)
                .frame(minHeight: 46)
                .glass(palette, radius: 23, strong: true)
                .padding(.bottom, 22)
                .transition(AnyTransition.move(edge: .bottom).combined(with: .opacity))
                .id(model.message)
                .onAppear(perform: schedule)
            }
        }
        .frame(maxWidth: .infinity)
        .animation(calm ? nil : Animation.spring(response: 0.42, dampingFraction: 0.85))
    }
    private func schedule() {
        let text = model.message
        guard model.online else { return }
        DispatchQueue.main.asyncAfter(deadline: .now() + 4.5) {
            if model.message == text && model.online { model.message = "" }
        }
    }
}

// MARK: - Overview

private struct OverviewPage: View {
    @ObservedObject var model: ClientModel
    let palette: Palette
    let shown: Bool
    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            Hero(model: model, palette: palette, shown: shown).entrance(shown, 1)
            HStack(alignment: .top, spacing: 16) {
                dnsTile.entrance(shown, 2)
                connectTile("tcp", title: "TCP 连通", symbol: "arrow.left.arrow.right", phases: ["tls_ok", "tls_failed"], idle: "三个站点的 443 端口").entrance(shown, 3)
                connectTile("udp", title: "UDP 回包", symbol: "dot.radiowaves.left.and.right", phases: ["binding"], idle: "两个独立 STUN 服务").entrance(shown, 4)
            }
            HStack(alignment: .top, spacing: 16) {
                PlatformCard(model: model, palette: palette, id: "x", name: "X", url: "https://x.com/").entrance(shown, 5)
                PlatformCard(model: model, palette: palette, id: "tiktok", name: "TikTok", url: "https://www.tiktok.com/").entrance(shown, 6)
            }
            Text("客户端和引擎分别访问官方网页入口。使用分流时，各平台可能看到不同的出口。")
                .font(.system(size: 12)).foregroundColor(palette.muted).padding(.leading, 4)
                .entrance(shown, 7)
        }
    }
    private var dnsTile: some View {
        let statuses = model.sites(in: "dns").map { model.status(of: $0[0]) }
        let scan = model.scan
        let value: Int? = scan.map { $0.dns.addresses.count }
        return MetricTile(palette: palette, title: "DNS 解析器", symbol: "globe", statuses: statuses, value: value, suffix: " 个",
                          note: scan == nil ? "递归解析器的出口地址" : dnsTitle(scan?.dns))
    }
    private func connectTile(_ group: String, title: String, symbol: String, phases: Set<String>, idle: String) -> some View {
        let sites = model.sites(in: group)
        let rows = sites.compactMap { model.scan?.rows[$0[0]] }
        let tried: Set<String> = group == "tcp" ? ["connect", "tls_ok", "tls_failed"] : ["reply", "binding"]
        let reached = rows.contains { tried.contains($0.phase ?? "") }
        let successes = rows.filter { phases.contains($0.phase ?? "") && (group != "udp" || $0.status == "ok") }.count
        let note: String
        if group == "tcp" {
            note = reached ? "\(rows.filter { $0.phase == "tls_ok" }.count) 站完成 TLS 证书校验" : (model.running ? "正在检查端口和证书" : idle)
        } else {
            note = reached ? "已取得有效 STUN 回包的站点" : (model.running ? "正在等待 STUN 回包" : idle)
        }
        return MetricTile(palette: palette, title: title, symbol: symbol, statuses: sites.map { model.status(of: $0[0]) },
                          value: reached ? successes : nil, suffix: " / \(sites.count)", note: note)
    }
}

private struct Hero: View {
    @ObservedObject var model: ClientModel
    let palette: Palette
    let shown: Bool
    private let shineBox = State<Bool>(initialValue: false)
    private var shine: Bool { get { shineBox.wrappedValue } nonmutating set { shineBox.wrappedValue = newValue } }
    var body: some View {
        HStack(alignment: .center, spacing: 28) {
            VStack(alignment: .leading, spacing: 0) {
                headline
                Text("对照多个站点看到的公网 IP，并核对 DNS 解析器、TCP 与 TLS、UDP 回包和常用平台入口。")
                    .font(.system(size: 13.5)).foregroundColor(palette.muted).lineSpacing(3)
                    .fixedSize(horizontal: false, vertical: true)
                    .frame(maxWidth: 470, alignment: .leading)
                    .padding(.top, 10)
                ExitWell(model: model, palette: palette).padding(.top, 22)
                actions.padding(.top, 22)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            VStack(spacing: 8) {
                ScopeDial(palette: palette, segments: segments, running: model.running,
                          completed: model.scan?.ended != nil && model.scan?.cancelled == false, state: dialState,
                          open: { group in model.category = group; model.go(.checks) })
                Legend(palette: palette)
            }
        }
        .padding(.horizontal, 40).padding(.vertical, 30)
        .frame(maxWidth: .infinity, minHeight: 392)
        .glass(palette, radius: 34)
        .onAppear { if shown { sweep() } }
        .onChange(of: shown) { if $0 { sweep() } }
        .onChange(of: model.scan?.ended != nil && model.scan?.cancelled == false) { if $0 { sweep() } }
    }
    private var headline: some View {
        let title = Text("检查你的网络出口").font(.system(size: 38, weight: .bold))
        let glint = palette.dark ? rgb(167, 243, 208, 0.95) : rgb(20, 184, 138, 0.9)
        return title
            .foregroundColor(palette.ink)
            .overlay(GeometryReader { geo in
                LinearGradient(gradient: Gradient(colors: [glint.opacity(0), glint, glint.opacity(0)]), startPoint: .leading, endPoint: .trailing)
                    .frame(width: geo.size.width * 0.45)
                    .offset(x: shine ? geo.size.width * 1.1 : -geo.size.width * 0.55)
            }
            .mask(title))
            .fixedSize()
            .accessibilityAddTraits(.isHeader)
    }
    private var segments: [DialSegment] {
        ScopeDial.groups.flatMap { group in
            model.sites(in: group.0).map { site in DialSegment(id: site[0], group: group.0, name: site[2], status: model.status(of: site[0])) }
        }
    }
    private var dialState: String {
        guard let scan = model.scan else { return "待开始" }
        if scan.running { return "检测中" }
        if scan.profiling { return "分析出口" }
        return scan.cancelled ? "已停止" : "已完成"
    }
    private var actions: some View {
        HStack(spacing: 12) {
            // While the engine is still starting there is no error yet, so the main action just waits.
            if model.online || model.message.isEmpty {
                Button(action: model.start) {
                    HStack(spacing: 11) {
                        ZStack {
                            Circle().fill(Color.white.opacity(0.18)).frame(width: 30, height: 30)
                            Image(systemName: model.running ? "waveform.path.ecg" : "play.fill").font(.system(size: 11, weight: .bold))
                        }
                        Text(model.running ? "正在检测" : (model.scan == nil ? "开始体检" : "重新体检"))
                    }
                }
                .buttonStyle(HaloButtonStyle(palette: palette))
                .disabled(!model.online || model.busy || model.running)
                .help("开始一轮检测（⌘R）")
            } else {
                Button(action: { model.connect() }) {
                    HStack(spacing: 11) {
                        ZStack {
                            Circle().fill(Color.white.opacity(0.18)).frame(width: 30, height: 30)
                            Image(systemName: "arrow.clockwise").font(.system(size: 11, weight: .bold))
                        }
                        Text("重新连接")
                    }
                }
                .buttonStyle(HaloButtonStyle(palette: palette))
            }
            if model.running || model.scan?.profiling == true {
                Button(action: { model.send("cancel") }) { Label("停止体检", systemImage: "stop.fill") }
                    .buttonStyle(PillButtonStyle(palette: palette, height: 42))
                    .disabled(model.busy)
            }
            if model.retryAvailable {
                Button(action: { model.send("retry-ip") }) { Label("重试未取得的 IP", systemImage: "arrow.clockwise") }
                    .buttonStyle(PillButtonStyle(palette: palette, height: 42))
                    .disabled(!model.online || model.busy)
            }
        }
    }
    private func sweep() {
        guard !calm else { return }
        shine = false
        DispatchQueue.main.async {
            withAnimation(Animation.easeInOut(duration: 1.6).delay(0.5)) { shine = true }
        }
    }
}

private struct ExitWell: View {
    @ObservedObject var model: ClientModel
    let palette: Palette
    var body: some View {
        let ip = model.currentIP
        let text = ip.isEmpty ? (model.running ? "正在查询…" : "—") : ip
        return VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 10) {
                Text("公网出口 IP").font(.system(size: 12.5, weight: .semibold)).foregroundColor(palette.muted)
                Spacer(minLength: 6)
                if (model.scan?.exits.count ?? 0) > 1 { ExitMenu(model: model, palette: palette) }
                if !ip.isEmpty {
                    Button(action: { model.copy(ip, feedback: "出口 IP 已复制") }) {
                        Image(systemName: "doc.on.doc").font(.system(size: 12, weight: .semibold)).foregroundColor(palette.pine)
                    }
                    .buttonStyle(PlainButtonStyle())
                    .help("复制 IP")
                }
            }
            DecodingText(text: text, font: .system(size: ip.contains(":") ? 22 : 32, weight: .bold, design: .monospaced),
                         color: ip.isEmpty ? palette.faint : palette.ink)
                .copyable()
            Text(note(ip)).font(.system(size: 12.5)).foregroundColor(palette.muted).lineLimit(2)
        }
        .padding(.horizontal, 20).padding(.vertical, 16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .well(palette, radius: 22)
    }
    private func note(_ ip: String) -> String {
        guard !ip.isEmpty else {
            if model.running { return "正在向多个站点查询" }
            return model.scan == nil ? "开始体检后显示各站点确认的地址" : "本轮各路径均未取得公网 IP，可在检测明细中重试"
        }
        let found = model.scan?.exits.first { $0.ip == ip }
        let names = (model.snapshot?.sites ?? []).filter { $0.count > 2 && found?.keys.contains($0[0]) == true }.map { $0[2] }
        let family = ip.contains(":") ? "IPv6" : "IPv4"
        return names.isEmpty ? family : family + " · " + names.joined(separator: "、") + " 观察到此地址"
    }
}

private struct ExitMenu: View {
    @ObservedObject var model: ClientModel
    let palette: Palette
    var body: some View {
        Menu {
            ForEach(model.scan?.exits ?? [], id: \.ip) { exit in
                Button(exit.ip) { model.select(exit.ip) }
            }
        } label: {
            Text("切换出口").font(.system(size: 12, weight: .semibold))
        }
        .menuStyle(BorderlessButtonMenuStyle())
        .fixedSize()
        .disabled(!model.online || model.cityBusy("remote"))
    }
}

private struct Legend: View {
    let palette: Palette
    var body: some View {
        HStack(spacing: 14) {
            item("ok", "通过"); item("partial", "部分通过"); item("fail", "未通过"); item("unknown", "未确认")
        }
    }
    private func item(_ status: String, _ title: String) -> some View {
        HStack(spacing: 5) {
            Circle().fill(palette.status(status)).frame(width: 8, height: 8)
            Text(title).font(.system(size: 11.5)).foregroundColor(palette.muted)
        }
    }
}

private struct MetricTile: View {
    let palette: Palette
    let title: String
    let symbol: String
    let statuses: [String]
    let value: Int?
    let suffix: String
    let note: String
    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 10) {
                Image(systemName: symbol)
                    .font(.system(size: 13, weight: .semibold))
                    .foregroundColor(palette.pine)
                    .frame(width: 32, height: 32)
                    .background(RoundedRectangle(cornerRadius: 11, style: .continuous).fill(palette.okBg))
                Text(title).font(.system(size: 13, weight: .semibold)).foregroundColor(palette.inkSoft)
                Spacer(minLength: 6)
                HStack(spacing: 6) {
                    ForEach(Array(statuses.enumerated()), id: \.offset) { entry in
                        Circle().fill(palette.status(entry.element)).frame(width: 10, height: 10)
                            .modifier(Breathing(active: entry.element == "working"))
                            .id(entry.element)
                            .help(statusTitle(entry.element))
                    }
                }
            }
            Group {
                if let shown = value {
                    CountingText(value: shown, suffix: suffix, font: Font.system(size: 30, weight: .bold, design: .rounded).monospacedDigit(), color: palette.ink)
                } else {
                    Text("—").font(.system(size: 30, weight: .bold, design: .rounded)).foregroundColor(palette.faint)
                }
            }
            .padding(.top, 18)
            Text(note).font(.system(size: 12.5)).foregroundColor(palette.muted).lineLimit(2).padding(.top, 6)
        }
        .padding(20)
        .frame(maxWidth: .infinity, minHeight: 140, alignment: .topLeading)
        .glass(palette, radius: 26)
    }
}

private struct PlatformCard: View {
    @ObservedObject var model: ClientModel
    let palette: Palette
    let id: String
    let name: String
    let url: String
    var body: some View {
        let rows = model.scan?.rows ?? [:]
        let client = rows["browser-" + id], engine = rows["site-" + id]
        let found = [client, engine].compactMap { $0 }
        let status = combinedStatus(found)
        return VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 10) {
                Circle().fill(palette.status(status)).frame(width: 10, height: 10)
                    .modifier(Breathing(active: status == "working")).id(status)
                Text(name).font(.system(size: 17, weight: .bold)).foregroundColor(palette.ink)
                Spacer(minLength: 6)
                if let link = URL(string: url) {
                    Link(destination: link) {
                        HStack(spacing: 4) {
                            Text("打开官方入口")
                            Image(systemName: "arrow.up.right")
                        }
                        .font(.system(size: 12, weight: .semibold))
                        .foregroundColor(palette.pine)
                    }
                }
            }
            Text(platformAdvice(found)).font(.system(size: 13)).foregroundColor(palette.inkSoft)
                .fixedSize(horizontal: false, vertical: true)
            Spacer(minLength: 2)
            VStack(alignment: .leading, spacing: 3) {
                Text("客户端 · " + httpLabel(client))
                Text("引擎 · " + httpLabel(engine))
            }
            .font(.system(size: 11.5)).foregroundColor(palette.muted)
        }
        .padding(20)
        .frame(maxWidth: .infinity, minHeight: 150, alignment: .topLeading)
        .glass(palette, radius: 26)
    }
}

// MARK: - Score

private struct ScorePage: View {
    @ObservedObject var model: ClientModel
    let palette: Palette
    let shown: Bool
    var body: some View {
        let profile = model.profile
        return VStack(alignment: .leading, spacing: 16) {
            header.entrance(shown, 1)
            HStack(alignment: .center, spacing: 26) {
                ScoreGauge(palette: palette, score: profile?.score, working: profile?.status == "working")
                facts(profile)
            }
            .padding(26)
            .frame(maxWidth: .infinity, alignment: .leading)
            .glass(palette, radius: 30)
            .entrance(shown, 2)
            if let data = profile, data.status == "done" {
                advice(data).entrance(shown, 3)
                parts(data).entrance(shown, 4)
                sources(data).entrance(shown, 5)
            } else {
                pending(profile).entrance(shown, 3)
            }
        }
    }
    private var header: some View {
        HStack(alignment: .center, spacing: 14) {
            VStack(alignment: .leading, spacing: 5) {
                Label("IP 评分与建议", systemImage: "shield.lefthalf.fill")
                    .font(.system(size: 20, weight: .bold)).foregroundColor(palette.ink)
                Text("交叉核对地址库、BGP 宣告、网络类型和两份公开风险名单。")
                    .font(.system(size: 12.5)).foregroundColor(palette.muted)
            }
            Spacer(minLength: 10)
            if (model.scan?.exits.count ?? 0) > 1 { ExitMenu(model: model, palette: palette) }
            Text(model.currentIP.isEmpty ? "尚无出口" : model.currentIP)
                .font(.system(size: 13, weight: .semibold, design: .monospaced))
                .foregroundColor(palette.ink)
                .padding(.horizontal, 14).frame(height: 36)
                .background(Capsule().fill(palette.glassStrong))
                .overlay(Capsule().strokeBorder(palette.hair, lineWidth: 1))
                .copyable()
        }
        .padding(22)
        .glass(palette, radius: 28)
    }
    private func facts(_ p: Profile?) -> some View {
        VStack(spacing: 12) {
            HStack(spacing: 12) {
                fact("地理位置", p?.location)
                fact("自治系统", p?.asNumber)
            }
            HStack(spacing: 12) {
                fact("运营商", p?.carrier)
                fact("接入类型", p?.network?.label)
            }
        }
        .frame(maxWidth: .infinity)
    }
    private func fact(_ title: String, _ value: String?) -> some View {
        let text = (value?.isEmpty == false ? value : nil) ?? "—"
        return VStack(alignment: .leading, spacing: 6) {
            Text(title).font(.system(size: 11.5, weight: .semibold)).foregroundColor(palette.muted)
            Text(text).font(.system(size: 15, weight: .bold)).foregroundColor(palette.ink)
                .lineLimit(2).fixedSize(horizontal: false, vertical: true).copyable()
        }
        .padding(16)
        .frame(maxWidth: .infinity, minHeight: 78, alignment: .topLeading)
        .well(palette, radius: 18)
    }
    private func advice(_ data: Profile) -> some View {
        let hits = data.hits ?? []
        return VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 10) {
                Text("分析与建议").font(.system(size: 16, weight: .bold)).foregroundColor(palette.ink)
                Spacer()
                StatusChip(palette: palette, status: hits.isEmpty ? "ok" : "partial",
                           text: hits.isEmpty ? "公开名单未命中" : "命中 \(hits.count) 家 · " + hits.joined(separator: "、"))
            }
            ForEach(data.advice ?? [], id: \.self) { line in
                HStack(alignment: .firstTextBaseline, spacing: 8) {
                    Circle().fill(palette.signal).frame(width: 5, height: 5).offset(y: -2)
                    Text(line).font(.system(size: 13)).foregroundColor(palette.inkSoft).fixedSize(horizontal: false, vertical: true).copyable()
                }
            }
            if let n = data.network {
                Text(uniqueText([n.detail, n.tags.joined(separator: "、")]).joined(separator: " · "))
                    .font(.system(size: 12)).foregroundColor(palette.muted)
            }
        }
        .padding(22)
        .frame(maxWidth: .infinity, alignment: .leading)
        .glass(palette, radius: 28)
    }
    private func parts(_ data: Profile) -> some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("评分依据").font(.system(size: 16, weight: .bold)).foregroundColor(palette.ink)
            ForEach(data.score?.parts ?? [], id: \.label) { part in
                VStack(alignment: .leading, spacing: 6) {
                    HStack {
                        Text(part.label).font(.system(size: 13, weight: .semibold)).foregroundColor(palette.ink)
                        Spacer()
                        Text((part.points.map(String.init) ?? "待核验") + " / \(part.maximum)")
                            .font(Font.system(size: 13, weight: .bold, design: .rounded).monospacedDigit())
                            .foregroundColor(part.points == nil ? palette.muted : palette.ink)
                    }
                    Meter(palette: palette, fraction: part.points.map { Double($0) / Double(max(1, part.maximum)) })
                    Text(part.detail).font(.system(size: 12)).foregroundColor(palette.muted).fixedSize(horizontal: false, vertical: true)
                }
            }
        }
        .padding(22)
        .frame(maxWidth: .infinity, alignment: .leading)
        .glass(palette, radius: 28)
    }
    private func sources(_ data: Profile) -> some View {
        DisclosureGroup {
            VStack(alignment: .leading, spacing: 10) {
                ForEach(evidenceOrder, id: \.self) { name in
                    if let source = data.sources?[name] {
                        VStack(alignment: .leading, spacing: 3) {
                            if let link = source.url.flatMap(URL.init(string:)), link.scheme == "https" {
                                Link(name, destination: link).font(.system(size: 12.5, weight: .semibold)).foregroundColor(palette.pine)
                            } else {
                                Text(name).font(.system(size: 12.5, weight: .semibold)).foregroundColor(palette.ink)
                            }
                            Text(evidenceDescription(source)).font(.system(size: 12)).foregroundColor(palette.muted)
                                .fixedSize(horizontal: false, vertical: true).copyable()
                        }
                    }
                }
                Text("查询时间 · " + observedTime(data.checked)).font(.system(size: 11.5)).foregroundColor(palette.faint)
            }
            .padding(.top, 10)
            .frame(maxWidth: .infinity, alignment: .leading)
        } label: {
            Text("来源记录").font(.system(size: 14, weight: .bold)).foregroundColor(palette.ink)
        }
        .padding(22)
        .glass(palette, radius: 28)
    }
    private func pending(_ p: Profile?) -> some View {
        VStack(alignment: .leading, spacing: 12) {
            if p?.status == "working" {
                HStack(spacing: 10) {
                    ProgressView().controlSize(.small)
                    Text("正在交叉核验出口资料…").font(.system(size: 13, weight: .semibold)).foregroundColor(palette.inkSoft)
                }
            } else if !model.currentIP.isEmpty {
                Button(action: { model.send("profile", ["ip": model.currentIP]) }) { Label("分析此出口", systemImage: "sparkle.magnifyingglass") }
                    .buttonStyle(PillButtonStyle(palette: palette))
                    .disabled(!model.online || model.busy)
            }
            Text(p?.error ?? "评分核对两份公开风险名单、BGP 宣告和地址库。缺失数据时显示可能的分数区间。")
                .font(.system(size: 12.5)).foregroundColor(palette.muted).fixedSize(horizontal: false, vertical: true)
        }
        .padding(22)
        .frame(maxWidth: .infinity, alignment: .leading)
        .glass(palette, radius: 28)
    }
    private func evidenceDescription(_ item: Evidence) -> String {
        if !item.ok { return item.error ?? "未取得来源记录" }
        let marked = item.state == "hit" ? "命中 " + (item.match ?? "") : (item.state == "clear" ? "未见命中" : nil)
        let published = item.published.map { DateFormatter.localizedString(from: Date(timeIntervalSince1970: $0), dateStyle: .medium, timeStyle: .short) }
        return uniqueText([item.location, item.asn.map { "AS\($0)" }, item.asns?.map { "AS\($0)" }.joined(separator: " / "),
                           item.prefix, item.isp, item.org, item.types?.joined(separator: "、"), marked, item.scope, item.credit,
                           published]).joined(separator: " · ")
    }
}

/// A thin bar that grows to its value.
private struct Meter: View {
    let palette: Palette
    let fraction: Double?
    private let shownBox = State<CGFloat>(initialValue: 0)
    private var shown: CGFloat { get { shownBox.wrappedValue } nonmutating set { shownBox.wrappedValue = newValue } }
    var body: some View {
        GeometryReader { geo in
            ZStack(alignment: .leading) {
                Capsule().fill(palette.track)
                Capsule()
                    .fill(LinearGradient(gradient: Gradient(colors: [palette.glow, palette.signal]), startPoint: .leading, endPoint: .trailing))
                    .frame(width: geo.size.width * shown)
            }
        }
        .frame(height: 6)
        .onAppear(perform: update)
        .onChange(of: fraction ?? -1) { _ in update() }
    }
    private func update() {
        let goal = CGFloat(max(0, min(1, fraction ?? 0)))
        if calm { shown = goal } else { withAnimation(.spring(response: 0.8, dampingFraction: 0.85)) { shown = goal } }
    }
}

// MARK: - Cities

private struct CityPage: View {
    @ObservedObject var model: ClientModel
    let palette: Palette
    let shown: Bool
    var body: some View {
        let local: CityRun? = model.snapshot?.latency.local[String(model.family)]
        let remote: CityRun? = model.snapshot?.latency.remote[model.currentIP]
        var stamps = [String]()
        if let run = local { stamps.append("本机测量 · " + observedTime(run.ended ?? run.started)) }
        if let run = remote { stamps.append("出口回测 · " + observedTime(run.ended ?? run.started)) }
        return VStack(alignment: .leading, spacing: 16) {
            HStack(alignment: .top, spacing: 16) {
                localCard.entrance(shown, 1)
                remoteCard.entrance(shown, 2)
            }
            VStack(spacing: 0) {
                HStack(spacing: 14) {
                    Text("城市测点").frame(maxWidth: .infinity, alignment: .leading)
                    ForEach(["本机 ICMP", "本机 TCP", "TLS 握手", "探针 ICMP"], id: \.self) { title in
                        Text(title).frame(width: 112, alignment: .leading)
                    }
                }
                .font(.system(size: 11.5, weight: .semibold)).foregroundColor(palette.muted)
                .padding(.horizontal, 22).padding(.top, 16).padding(.bottom, 8)
                ForEach(cityOrder, id: \.self) { key in
                    if let city = model.snapshot?.cities[key] {
                        CityLine(model: model, palette: palette, key: key, city: city, near: local?.rows[key], far: remote?.rows[key])
                    }
                }
            }
            .padding(.bottom, 8)
            .glass(palette, radius: 28)
            .entrance(shown, 3)
            VStack(alignment: .leading, spacing: 4) {
                Text("显示成功样本的中位数。TUN 可能提前回应 ICMP 或 TCP，TLS 耗时还包含协议交互。回测需要出口响应 ICMP。")
                if !stamps.isEmpty {
                    Text(stamps.joined(separator: "    "))
                }
            }
            .font(.system(size: 12)).foregroundColor(palette.muted).padding(.leading, 4)
            .entrance(shown, 4)
        }
    }
    private var localCard: some View {
        let busy = model.cityBusy("local")
        return VStack(alignment: .leading, spacing: 12) {
            Label("本机 → 城市", systemImage: "location.fill").font(.system(size: 16, weight: .bold)).foregroundColor(palette.ink)
            Text("系统路由 · 每站 3 次 ICMP 和 TCP 443，并验证 TLS 握手。").font(.system(size: 12.5)).foregroundColor(palette.muted)
                .fixedSize(horizontal: false, vertical: true)
            HStack(spacing: 12) {
                Picker("协议", selection: $model.family) {
                    Text("IPv4").tag(4)
                    Text("IPv6").tag(6)
                }
                .pickerStyle(SegmentedPickerStyle()).labelsHidden().frame(width: 130)
                .disabled(busy)
                Button(action: { model.measure("local") }) {
                    Label(busy ? "停止本机测量" : "测本机延迟", systemImage: busy ? "stop.fill" : "bolt.fill")
                }
                .buttonStyle(PillButtonStyle(palette: palette))
                .disabled(!model.online || model.busy)
            }
        }
        .padding(22)
        .frame(maxWidth: .infinity, minHeight: 150, alignment: .topLeading)
        .glass(palette, radius: 28)
    }
    private var remoteCard: some View {
        let busy = model.cityBusy("remote")
        return VStack(alignment: .leading, spacing: 12) {
            Label("城市探针 → 出口 IP", systemImage: "globe").font(.system(size: 16, weight: .bold)).foregroundColor(palette.ink)
            Text("回测会把所选 IP 提交给 Globalping，生成可公开查询的测量记录，开始前会再确认一次。")
                .font(.system(size: 12.5)).foregroundColor(palette.muted).fixedSize(horizontal: false, vertical: true)
            HStack(spacing: 12) {
                Text(model.currentIP.isEmpty ? "尚无出口" : model.currentIP)
                    .font(.system(size: 12.5, weight: .semibold, design: .monospaced)).foregroundColor(palette.ink)
                    .lineLimit(1).truncationMode(.middle)
                if (model.scan?.exits.count ?? 0) > 1 { ExitMenu(model: model, palette: palette) }
                Spacer(minLength: 4)
                Button(action: measureRemote) {
                    Label(busy ? "停止等待回测" : "回测所选 IP", systemImage: busy ? "stop.fill" : "antenna.radiowaves.left.and.right")
                }
                .buttonStyle(PillButtonStyle(palette: palette))
                .disabled(!model.online || model.busy || model.currentIP.isEmpty)
            }
        }
        .padding(22)
        .frame(maxWidth: .infinity, minHeight: 150, alignment: .topLeading)
        .glass(palette, radius: 28)
    }
    private func measureRemote() {
        if model.cityBusy("remote") { model.measure("remote"); return }
        let ip = model.currentIP
        guard !ip.isEmpty, confirmRemote(ip) else { return }
        model.measure("remote")
    }
}

private struct CityLine: View {
    @ObservedObject var model: ClientModel
    let palette: Palette
    let key: String
    let city: City
    let near: CityRow?
    let far: CityRow?
    private static let codes = ["shanghai": "SHA", "tokyo": "TYO", "washington": "WAS", "san-francisco": "SFO", "london": "LON"]
    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            Rectangle().fill(palette.hair).frame(height: 1)
            HStack(alignment: .top, spacing: 14) {
                VStack(alignment: .leading, spacing: 4) {
                    HStack(spacing: 7) {
                        Text(city.name).font(.system(size: 15, weight: .bold)).foregroundColor(palette.ink)
                        Text(CityLine.codes[key] ?? "").font(.system(size: 10, weight: .bold, design: .monospaced)).foregroundColor(palette.pine)
                            .padding(.horizontal, 6).padding(.vertical, 2)
                            .background(Capsule().fill(palette.okBg))
                    }
                    Text(city.site).font(.system(size: 11.5)).foregroundColor(palette.muted).lineLimit(1)
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                LatencyCell(palette: palette, sample: near?.icmp, proto: "ICMP")
                LatencyCell(palette: palette, sample: near?.tcp, proto: "TCP")
                LatencyCell(palette: palette, sample: near?.tls, proto: "TLS")
                LatencyCell(palette: palette, sample: far?.icmp, proto: "ICMP")
            }
            .padding(.top, 8)
            DisclosureGroup(isExpanded: expanded) {
                details.padding(.top, 4)
            } label: {
                Text("测点与样本").font(.system(size: 11.5, weight: .semibold)).foregroundColor(palette.muted)
            }
            .padding(.bottom, 6)
        }
        .padding(.horizontal, 22)
    }
    private var expanded: Binding<Bool> {
        Binding(get: { model.expandedCities.contains(key) },
                set: { if $0 { model.expandedCities.insert(key) } else { model.expandedCities.remove(key) } })
    }
    private var details: some View {
        VStack(alignment: .leading, spacing: 5) {
            if let link = URL(string: city.source), link.scheme == "https" {
                Link(city.site, destination: link).font(.system(size: 12, weight: .semibold)).foregroundColor(palette.pine)
            }
            Text(uniqueText([city.host, near?.address, near?.resolver]).joined(separator: " · ")).copyable()
            if let probe = far?.probe { Text("回测探针 · " + probe) }
            ForEach(lines, id: \.self) { line in Text(line) }
        }
        .font(.system(size: 12)).foregroundColor(palette.muted)
        .frame(maxWidth: .infinity, alignment: .leading)
    }
    private var lines: [String] {
        let entries: [(String, Sample?)] = [("本机 ICMP", near?.icmp), ("TCP", near?.tcp), ("TLS", near?.tls), ("探针 ICMP", far?.icmp)]
        return entries.compactMap { entry in
            guard let sample = entry.1 else { return nil }
            let values = sample.samples?.map { duration($0.ms, $0.lt == true) }.joined(separator: "、")
            return uniqueText([entry.0, values, sample.note]).joined(separator: " · ")
        }
    }
}

private struct LatencyCell: View {
    let palette: Palette
    let sample: Sample?
    let proto: String
    private let fillBox = State<CGFloat>(initialValue: 0)
    private var fill: CGFloat { get { fillBox.wrappedValue } nonmutating set { fillBox.wrappedValue = newValue } }
    var body: some View {
        let ms = sample?.median_ms
        let tone = tier(ms)
        let caption = sample.map { s -> String in
            let counted = s.count(proto == "ICMP")
            return counted.isEmpty ? (s.note ?? "") : counted
        } ?? ""
        return VStack(alignment: .leading, spacing: 5) {
            Text(sample?.display(proto) ?? "—")
                .font(Font.system(size: 14, weight: .bold, design: .monospaced))
                .foregroundColor(ms == nil ? palette.faint : tone)
                .lineLimit(1).minimumScaleFactor(0.7)
            ZStack(alignment: .leading) {
                Capsule().fill(palette.track).frame(width: 96, height: 4)
                Capsule()
                    .fill(LinearGradient(gradient: Gradient(colors: [tone.opacity(0.6), tone]), startPoint: .leading, endPoint: .trailing))
                    .frame(width: 96 * fill, height: 4)
            }
            Text(caption).font(.system(size: 10.5)).foregroundColor(palette.muted).lineLimit(1)
        }
        .frame(width: 112, alignment: .leading)
        .onAppear(perform: grow)
        .onChange(of: ms ?? -1) { _ in grow() }
    }
    /// Bars use a square-root scale so short and long routes both stay readable.
    private func grow() {
        let goal = CGFloat(sample?.median_ms.map { min(1, ($0 / 300).squareRoot()) } ?? 0)
        if calm { fill = goal } else { withAnimation(.spring(response: 0.9, dampingFraction: 0.85)) { fill = goal } }
    }
    private func tier(_ ms: Double?) -> Color {
        guard let value = ms else { return palette.faint }
        let effective = proto == "TLS" ? value / 2 : value
        return effective <= 80 ? palette.signal : effective <= 180 ? palette.amber : palette.coral
    }
}

// MARK: - Checks

private struct ChecksPage: View {
    @ObservedObject var model: ClientModel
    let palette: Palette
    let shown: Bool
    @Namespace private var space
    private static let tabs: [(String, String)] = [("ip", "出口 IP"), ("dns", "DNS"), ("tcp", "TCP / TLS"), ("udp", "UDP"), ("platform", "平台")]
    var body: some View {
        let sites = model.sites(in: model.category)
        return VStack(alignment: .leading, spacing: 16) {
            HStack(alignment: .center, spacing: 14) {
                VStack(alignment: .leading, spacing: 5) {
                    Label("检测明细", systemImage: "list.bullet.rectangle").font(.system(size: 20, weight: .bold)).foregroundColor(palette.ink)
                    Text("按检测类型查看每条路径的结果和来源。").font(.system(size: 12.5)).foregroundColor(palette.muted)
                }
                Spacer(minLength: 10)
                tabs
            }
            .padding(22)
            .glass(palette, radius: 28)
            .entrance(shown, 1)
            if model.category == "dns" { policy.entrance(shown, 2) }
            if model.category == "ip" && model.retryAvailable {
                Button(action: { model.send("retry-ip") }) { Label("重试未取得的 IP", systemImage: "arrow.clockwise") }
                    .buttonStyle(PillButtonStyle(palette: palette))
                    .disabled(!model.online || model.busy)
                    .entrance(shown, 2)
            }
            VStack(spacing: 0) {
                ForEach(Array(sites.enumerated()), id: \.element) { entry in
                    CheckLine(model: model, palette: palette, site: entry.element, first: entry.offset == 0)
                }
            }
            .padding(.vertical, 6)
            .glass(palette, radius: 28)
            .entrance(shown, 3)
            Text(note).font(.system(size: 12)).foregroundColor(palette.muted).padding(.leading, 4).entrance(shown, 4)
        }
    }
    private var tabs: some View {
        HStack(spacing: 0) {
            ForEach(ChecksPage.tabs, id: \.0) { tab in
                self.tab(tab.0, tab.1)
            }
        }
        .padding(4)
        .background(Capsule().fill(palette.well))
        .overlay(Capsule().strokeBorder(palette.wellEdge, lineWidth: 1))
    }
    private func tab(_ id: String, _ title: String) -> some View {
        let on = model.category == id
        return Button(action: {
            if calm { model.category = id } else { withAnimation(.spring(response: 0.42, dampingFraction: 0.84)) { model.category = id } }
        }) {
            Text(title)
                .font(.system(size: 12.5, weight: .semibold))
                .foregroundColor(on ? palette.ink : palette.muted)
                .padding(.horizontal, 13).frame(height: 30)
                .background(ZStack {
                    if on {
                        Capsule().fill(palette.glassStrong)
                            .overlay(Capsule().strokeBorder(palette.hair, lineWidth: 1))
                            .matchedGeometryEffect(id: "tab", in: space)
                    }
                })
                .contentShape(Capsule())
        }
        .buttonStyle(PlainButtonStyle())
    }
    private var policy: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text("DNS 泄漏判断 · " + dnsTitle(model.scan?.dns)).font(.system(size: 16, weight: .bold)).foregroundColor(palette.ink)
                Spacer()
                StatusChip(palette: palette, status: dnsStatus, text: dnsTitle(model.scan?.dns))
            }
            Text("填写 DNS 服务商公布的递归出口，可以标出范围外的 DNS 样本。").font(.system(size: 12.5)).foregroundColor(palette.muted)
            HStack(spacing: 12) {
                TextField("预期递归解析器 IP 或 CIDR，可用逗号分隔", text: $model.policy, onCommit: apply)
                    .textFieldStyle(PlainTextFieldStyle())
                    .font(.system(size: 13, design: .monospaced))
                    .padding(.horizontal, 16).frame(height: 40)
                    .background(Capsule().fill(palette.glassStrong))
                    .overlay(Capsule().strokeBorder(palette.hair, lineWidth: 1))
                Button(action: apply) { Text("应用范围") }
                    .buttonStyle(PillButtonStyle(palette: palette))
                    .disabled(!model.online || model.busy)
            }
            if let dns = model.scan?.dns, !dns.outside.isEmpty {
                Text("范围外 · " + dns.outside.joined(separator: "、")).font(.system(size: 12.5, weight: .semibold)).foregroundColor(palette.coral).copyable()
            }
        }
        .padding(22)
        .glass(palette, radius: 28)
    }
    private var dnsStatus: String {
        switch model.scan?.dns.state {
        case "inside": return "ok"
        case "outside": return "fail"
        case "observed": return "unknown"
        default: return "idle"
        }
    }
    private func apply() { model.send("policy", ["policy": model.policy]) }
    private var note: String {
        switch model.category {
        case "ip": return "客户端 HTTPS 使用本机网络设置，引擎 HTTPS 使用诊断引擎的路径。分流时，不同站点可能看到不同的出口。"
        case "dns": return "bash.ws 记录本次查询使用的递归解析器出口；Akamai 回报系统解析器的出口地址。"
        case "tcp": return "TCP 只确认端口可连通；TLS 校验确认握手完成且证书有效。"
        case "udp": return "STUN 回包中的映射地址就是 UDP 出口。"
        default: return "HTTP 状态来自网页入口。登录、视频播放和账号限制需要在平台内确认。"
        }
    }
}

private struct CheckLine: View {
    @ObservedObject var model: ClientModel
    let palette: Palette
    let site: [String]
    let first: Bool
    var body: some View {
        let row = model.scan?.rows[site[0]]
        return VStack(spacing: 0) {
            if !first { Rectangle().fill(palette.hair).frame(height: 1).padding(.horizontal, 22) }
            HStack(alignment: .top, spacing: 14) {
                VStack(alignment: .leading, spacing: 4) {
                    Text(site[2]).font(.system(size: 14, weight: .bold)).foregroundColor(palette.ink)
                    if let link = URL(string: site[4]), link.scheme == "https" {
                        Link(site[3], destination: link).font(.system(size: 11.5)).foregroundColor(palette.pine)
                    } else {
                        Text(site[3]).font(.system(size: 11.5)).foregroundColor(palette.muted)
                    }
                }
                .frame(width: 180, alignment: .leading)
                VStack(alignment: .leading, spacing: 3) {
                    Text(row?.value ?? "等待检测").font(.system(size: 13.5, weight: .semibold, design: site[1] == "ip" ? .monospaced : .default))
                        .foregroundColor(row == nil ? palette.faint : palette.ink).copyable()
                    if let row = row {
                        if !row.detail.isEmpty { Text(row.detail).font(.system(size: 12)).foregroundColor(palette.muted).fixedSize(horizontal: false, vertical: true) }
                        if site[1] == "dns" {
                            ForEach(row.addresses, id: \.self) { ip in
                                Text(uniqueText([ip, row.records?[ip]]).joined(separator: " · "))
                                    .font(.system(size: 12, design: .monospaced)).foregroundColor(palette.inkSoft).copyable()
                            }
                        }
                        if let ms = row.ms { Text(duration(ms)).font(.system(size: 12, design: .monospaced)).foregroundColor(palette.muted) }
                    }
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                StatusChip(palette: palette, status: row?.status ?? (model.running ? "working" : "idle"))
            }
            .padding(.horizontal, 22).padding(.vertical, 13)
        }
    }
}
