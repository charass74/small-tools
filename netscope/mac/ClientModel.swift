import AppKit
import Foundation
import SwiftUI

struct SiteResult: Decodable {
    let status, value, detail: String
    let addresses: [String]
    let phase: String?
    let http: Int?
    let ms: Double?
    let records: [String:String]?
}
struct ExitIP: Decodable { let ip: String; let keys: [String] }
struct DNSState: Decodable { let state: String; let addresses, outside: [String] }
struct ScorePart: Decodable { let label, detail: String; let maximum: Int; let points: Int? }
struct Score: Decodable {
    let known, low, high: Int
    let value: Int?
    let parts: [ScorePart]
    var display: String { value.map(String.init) ?? (known > 0 ? "\(low)–\(high)" : "—") }
}
struct NetworkKind: Decodable { let label, detail: String; let tags: [String] }
struct Evidence: Decodable {
    let ok: Bool
    let url, error, country, code, region, city, isp, org, prefix, state, match, scope, credit: String?
    let asn: Int?
    let asns: [Int]?
    let types: [String]?
    let published: Double?
    var location: String {
        let regionName = code.flatMap { Locale(identifier:"zh_CN").localizedString(forRegionCode:$0) } ?? country
        return uniqueText([regionName, region, city]).joined(separator:" · ")
    }
}
struct Profile: Decodable {
    let ip, status: String
    let score: Score?
    let network: NetworkKind?
    let sources: [String:Evidence]?
    let hits, advice: [String]?
    let checked: Double?
    let error: String?
    var geo: [Evidence] { [sources?["IPQuery"], sources?["IPWhois"]].compactMap { $0 }.filter(\.ok) }
    var location: String { uniqueText(geo.map(\.location)).joined(separator:" / ") }
    var asNumber: String {
        let route = sources?["RIPEstat"]?.asns ?? []
        let values = route.isEmpty ? geo.compactMap(\.asn) : route
        return uniqueText(values.map { "AS\($0)" }).joined(separator:" / ")
    }
    var carrier: String { uniqueText(geo.map { $0.isp ?? $0.org }).joined(separator:" / ") }
}
struct ScanState: Decodable {
    let id: String
    let started: Double
    let ended: Double?
    let cancelled: Bool
    let rows: [String:SiteResult]
    let exits: [ExitIP]
    let profiles: [String:Profile]
    let dns: DNSState
    let ranges: [String]
    var running: Bool { ended == nil }
    var profiling: Bool { profiles.values.contains { $0.status == "working" } }
}
struct City: Decodable { let name, site, host, source: String }
struct Timing: Decodable { let ms: Double; let lt: Bool? }
struct Sample: Decodable {
    let status: String
    let attempts, received: Int?
    let median_ms: Double?
    let upper_bound: Bool?
    let note: String?
    let samples: [Timing]?
    func display(_ proto: String) -> String {
        if let value = median_ms { return duration(value, upper_bound == true) }
        if status == "working" { return "测量中" }
        if status == "stopped" { return "已停止" }
        if status == "done" { return proto == "TCP" ? "未建连" : proto == "TLS" ? "未完成" : "无回包" }
        return "未测得"
    }
    func count(_ ping: Bool) -> String {
        guard let sent = attempts, sent > 0, let n = received else { return "" }
        if ping { return "\(n)/\(sent) 回包 · 丢包 \(Int((100 * Double(sent - n) / Double(sent)).rounded()))%" }
        return "\(n)/\(sent) 成功"
    }
}
struct CityRow: Decodable {
    let address, resolver, probe: String?
    let icmp, tcp: Sample?
    let tls: Sample?
    enum CodingKeys: String, CodingKey { case address, resolver, probe, icmp, tcp, tls }
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy:CodingKeys.self)
        address = try c.decodeIfPresent(String.self, forKey:.address)
        resolver = try c.decodeIfPresent(String.self, forKey:.resolver)
        probe = try c.decodeIfPresent(String.self, forKey:.probe)
        icmp = try c.decodeIfPresent(Sample.self, forKey:.icmp)
        tcp = try c.decodeIfPresent(Sample.self, forKey:.tcp)
        let nested = c.contains(.tcp) ? try c.nestedContainer(keyedBy:CodingKeys.self, forKey:.tcp) : nil
        tls = try nested?.decodeIfPresent(Sample.self, forKey:.tls)
    }
}
struct CityRun: Decodable {
    let status: String
    let started: Double
    let ended: Double?
    let rows: [String:CityRow]
}
struct CityRuns: Decodable { let local, remote: [String:CityRun] }
struct Snapshot: Decodable {
    let scan: ScanState?
    let sites: [[String]]
    let cities: [String:City]
    let latency: CityRuns
}
struct Reply: Decodable { let seq: Int?; let state: Snapshot?; let error: String? }

let cityOrder = ["shanghai", "tokyo", "washington", "san-francisco", "london"]
let evidenceOrder = ["IPQuery", "IPWhois", "RIPEstat", "PeeringDB", "Spamhaus DROP", "blocklist.de"]
func uniqueText(_ values: [String?]) -> [String] {
    var seen = Set<String>()
    return values.compactMap { $0 }.filter { !$0.isEmpty && seen.insert($0).inserted }
}
func duration(_ value: Double, _ upper: Bool = false) -> String {
    let scale = value < 1 ? 1000.0 : 10.0
    let rounded = (upper ? ceil(value * scale) : (value * scale).rounded()) / scale
    if rounded == 0 && value > 0 { return "<0.001 ms" }
    return (upper ? "<" : "") + NSNumber(value:rounded).stringValue.replacingOccurrences(of:"\\.0$", with:"", options:.regularExpression) + " ms"
}
func observedTime(_ timestamp: Double?) -> String {
    guard let timestamp = timestamp else { return "—" }
    return DateFormatter.localizedString(from:Date(timeIntervalSince1970:timestamp), dateStyle:.none, timeStyle:.medium)
}

final class ClientModel: ObservableObject {
    @Published private(set) var snapshot: Snapshot?
    @Published private(set) var online = false
    @Published private(set) var busy = false
    @Published var message = ""
    @Published var selected = ""
    @Published var policy = ""
    @Published var family = 4
    @Published var page = Page.overview
    @Published var category = "ip"
    @Published var expandedCities = Set<String>()
    private var task: Process?
    private var input: FileHandle?
    private var timer: Timer?
    private var generation = UUID()
    private var sequence = 0
    private var waiting = [Int:String]()
    private let writer = DispatchQueue(label:"NetScope.pipe.write")
    private var reportData: Data?
    // A profile asked for while another command was in flight; sent once the engine is free.
    private var queuedProfile: String?
    var scan: ScanState? { snapshot?.scan }
    var currentIP: String {
        guard let exits = scan?.exits else { return "" }
        return exits.contains { $0.ip == selected } ? selected : (exits.first?.ip ?? "")
    }
    var profile: Profile? { scan?.profiles[currentIP] }
    var canExport: Bool { scan != nil || !(snapshot?.latency.local.isEmpty ?? true) }
    func cityBusy(_ mode: String) -> Bool {
        let jobs = mode == "local" ? snapshot?.latency.local : snapshot?.latency.remote
        return jobs?.values.contains { $0.status == "working" } == true
    }
    var active: Bool { online && (scan?.running == true || scan?.profiling == true || cityBusy("local") || cityBusy("remote")) }

    func connect(bundle: Bundle = .main) {
        shutdown()
        snapshot = nil; reportData = nil; selected = ""; message = ""; queuedProfile = nil
        guard let resources = bundle.resourceURL, let binary = bundle.executableURL else {
            message = "应用资源不完整，请从 DMG 重新拷贝 NetScope。"; return
        }
        let script = resources.appendingPathComponent("engine/native_engine.py")
        var choices: [(URL, Bool)] = []
        #if arch(arm64)
        choices.append((binary.deletingLastPathComponent().appendingPathComponent("NetScopeEngine-arm64"), true))
        #endif
        choices += ["/usr/local/bin/python3", "/Library/Frameworks/Python.framework/Versions/Current/bin/python3",
                    "/opt/homebrew/bin/python3", "/usr/bin/python3"].map { (URL(fileURLWithPath:$0), false) }
        guard FileManager.default.fileExists(atPath:script.path) else { message = "诊断引擎文件缺失。"; return }
        for (executable, bundled) in choices where FileManager.default.isExecutableFile(atPath:executable.path) {
            let worker = Process(), commands = Pipe(), replies = Pipe()
            worker.executableURL = executable
            worker.arguments = (bundled ? [] : ["-E"]) + ["-s", "-S", "-B", "-u", script.path]
            var env = ProcessInfo.processInfo.environment.filter { !$0.key.hasPrefix("PYTHON") }
            if bundled { env["PYTHONHOME"] = resources.appendingPathComponent("runtime").path }
            worker.environment = env; worker.standardInput = commands; worker.standardOutput = replies
            worker.standardError = FileHandle.nullDevice
            do { try worker.run() } catch { continue }
            let run = generation
            task = worker; input = commands.fileHandleForWriting
            let reader = replies.fileHandleForReading
            DispatchQueue.global(qos:.userInitiated).async { [weak self] in
                var buffer = Data()
                while true {
                    let chunk = reader.availableData
                    if chunk.isEmpty { break }
                    buffer.append(chunk)
                    while let end = buffer.firstIndex(of:10) {
                        let line = Data(buffer[..<end]); buffer.removeSubrange(...end)
                        let decoded = try? JSONDecoder().decode(Reply.self, from:line)
                        DispatchQueue.main.async { [weak self] in self?.receive(decoded, raw:line, run:run) }
                    }
                    if buffer.count > 4_194_304 { break }
                }
                DispatchQueue.main.async { [weak self] in
                    guard let me = self, me.generation == run else { return }
                    me.shutdown()
                    me.message = bundled ? "诊断引擎已退出，可点「重新连接」。" : "诊断引擎已退出。Intel Mac 需要 Python 3.9 或更新版本。"
                }
            }
            timer = Timer.scheduledTimer(withTimeInterval:0.65, repeats:true) { [weak self] _ in
                guard let me = self, me.active, me.waiting.isEmpty else { return }
                me.send("state")
            }
            send("state")
            return
        }
        message = "无法启动诊断引擎。请从 DMG 重新拷贝应用，Intel Mac 还需要 Python 3.9 或更新版本。"
    }
    func shutdown() {
        generation = UUID(); timer?.invalidate(); timer = nil
        try? input?.close(); input = nil
        if let worker = task, worker.isRunning { worker.terminate() }
        task = nil; waiting.removeAll(); online = false; busy = false
    }
    private func receive(_ reply: Reply?, raw: Data, run: UUID) {
        guard generation == run else { return }
        guard let reply = reply, let seq = reply.seq, let op = waiting.removeValue(forKey:seq) else {
            shutdown(); message = "无法读取诊断结果，请重新连接。"; return
        }
        busy = waiting.values.contains { $0 != "state" }
        if let error = reply.error { message = error; return }
        guard let updated = reply.state else { message = "未收到诊断状态。"; return }
        if scan?.id != updated.scan?.id { selected = "" }
        snapshot = updated; online = true; reportData = raw
        if op == "policy" { message = "已应用预期 DNS 范围" }
        if !busy, let ip = queuedProfile {
            queuedProfile = nil
            if scan?.profiles[ip] == nil && scan?.exits.contains(where: { $0.ip == ip }) == true { send("profile", ["ip":ip]) }
        }
    }
    func send(_ op: String, _ extra: [String:Any] = [:]) {
        guard let pipe = input, (!busy || op == "state") else { return }
        sequence += 1
        var args = extra
        if let id = scan?.id { args["id"] = id }
        guard var wire = try? JSONSerialization.data(withJSONObject:["seq":sequence, "op":op, "args":args]) else { return }
        wire.append(10); waiting[sequence] = op
        if op != "state" { busy = true; message = "" }
        let run = generation
        writer.async { [weak self] in
            do { try pipe.write(contentsOf:wire) } catch {
                DispatchQueue.main.async {
                    guard let me = self, me.generation == run else { return }
                    me.shutdown(); me.message = "与诊断引擎的连接已关闭。"
                }
            }
        }
    }
    func select(_ ip: String) {
        selected = ip
        guard !ip.isEmpty, scan?.profiles[ip] == nil else { return }
        // send() drops commands while another is in flight, so remember this one instead of losing it.
        if busy { queuedProfile = ip } else { send("profile", ["ip":ip]) }
    }
    func start() { send("start", ["policy":policy]) }
    func measure(_ mode: String) {
        if mode == "remote" && !cityBusy("remote") { selected = currentIP }
        let args: [String:Any] = ["mode":mode, "family":family, "ip":currentIP]
        send(cityBusy(mode) ? "stop-city-ping" : "city-ping", args)
    }
    func export() {
        guard canExport else { return }
        let panel = NSSavePanel(); panel.nameFieldStringValue = "NetScope-\(Int(Date().timeIntervalSince1970)).json"
        panel.canCreateDirectories = true
        if panel.runModal() == .OK, let url = panel.url {
            do {
                try writeReport(to:url)
                message = "已导出 \(url.lastPathComponent)"
            } catch { message = "未能保存报告 · " + error.localizedDescription }
        }
    }
    func writeReport(to url: URL) throws {
        guard let data = reportData,
              let packet = try JSONSerialization.jsonObject(with:data) as? [String:Any],
              var report = packet["state"] as? [String:Any] else { throw CocoaError(.fileReadCorruptFile) }
        report["app"] = "NetScope 1.4.0 macOS"; report["exported"] = ISO8601DateFormatter().string(from:Date())
        try JSONSerialization.data(withJSONObject:report, options:[.prettyPrinted,.sortedKeys]).write(to:url, options:.atomic)
    }
    func copy(_ text: String, feedback: String) {
        NSPasteboard.general.clearContents(); NSPasteboard.general.setString(text, forType:.string); message = feedback
    }
    func copyReport() {
        var lines = ["NetScope · macOS 网络体检"]
        if let scan = scan {
            lines.append("检测时间 · " + observedTime(scan.started))
            for exit in scan.exits {
                let profile = scan.profiles[exit.ip]
                lines.append(uniqueText([exit.ip, profile?.score.map { "评分 \($0.display)/100" },
                                profile?.location, profile?.asNumber, profile?.network?.label]).joined(separator:" · "))
                lines.append(contentsOf:profile?.advice ?? [])
            }
            for site in snapshot?.sites ?? [] {
                if let row = scan.rows[site[0]] {
                    lines.append(([site[2], site[3], row.value, row.detail] + row.addresses).filter { !$0.isEmpty }.joined(separator:" · "))
                }
            }
        }
        if let snap = snapshot {
            for (mode, jobs) in [("本机", snap.latency.local), ("回测", snap.latency.remote)] {
                for key in jobs.keys.sorted() {
                    guard let run = jobs[key] else { continue }
                    lines.append(mode + " · " + key + " · " + observedTime(run.started))
                    for city in cityOrder {
                        guard let row = run.rows[city], let name = snap.cities[city]?.name else { continue }
                        let samples = [("ICMP",row.icmp), ("TCP",row.tcp), ("TLS",row.tls)].compactMap { name, sample in
                            sample.map { name + " " + $0.display(name) + " " + $0.count(name == "ICMP") }
                        }
                        lines.append(([name] + uniqueText([row.address,row.probe]) + samples).joined(separator:" · "))
                    }
                }
            }
        }
        copy(lines.joined(separator:"\n"), feedback:"摘要已复制")
    }
}
