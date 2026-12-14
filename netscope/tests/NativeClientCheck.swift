import AppKit
import SwiftUI

// This executable is built separately from the application and never distributed.
@main
struct NativeClientCheck {
    static func wait(_ label: String, _ test: () -> Bool) {
        let end = Date().addingTimeInterval(12)
        while !test() && Date() < end { _ = RunLoop.main.run(mode:.default, before:Date().addingTimeInterval(0.025)) }
        precondition(test(), label)
    }
    static func main() throws {
        let app = Bundle(path:CommandLine.arguments[1])!
        let model = ClientModel()
        model.connect(bundle:app)
        defer { model.shutdown() }
        wait("Native pipe did not connect: " + model.message) { model.online }
        precondition(model.snapshot?.sites.count == 20 && model.snapshot?.cities.count == 5)
        precondition(model.scan == nil)
        model.measure("local")
        wait("No standalone city job") { !model.busy && model.snapshot?.latency.local["4"] != nil }
        if model.cityBusy("local") {
            model.measure("local")
            wait("Could not stop city job") { !model.busy && !model.cityBusy("local") }
        }
        model.policy = "invalid range"; model.start()
        wait("Invalid range was accepted") { !model.busy && !model.message.isEmpty && model.scan == nil }
        model.policy = ""; model.start()
        wait("No native scan") { !model.busy && model.scan != nil }
        model.send("cancel")
        wait("Cancel did not update the desktop") { !model.busy && model.scan?.cancelled == true }
        let report = URL(fileURLWithPath:CommandLine.arguments[2])
        try model.writeReport(to:report)
        let record = try JSONSerialization.jsonObject(with:Data(contentsOf:report)) as! [String:Any]
        precondition(record["app"] as? String == "NetScope 1.4.0 macOS" && record["seq"] == nil)
        let scan = record["scan"] as! [String:Any]
        precondition(scan["client"] as? String == "macOS 客户端" && scan["ticket"] == nil)
        precondition((scan["rows"] as? [String:Any])?.count == 20)
        let fixture = Data(#"{"address":"8.8.4.4","icmp":{"status":"done","attempts":3,"received":2,"upper_bound":false,"median_ms":17.5,"samples":[{"ms":17},{"ms":18}]},"tcp":{"status":"done","attempts":3,"received":3,"median_ms":11,"tls":{"status":"done","attempts":3,"received":3,"median_ms":29}}}"#.utf8)
        let row = try JSONDecoder().decode(CityRow.self, from:fixture)
        precondition(row.icmp?.count(true) == "2/3 回包 · 丢包 33%" && row.tls?.display("TLS") == "29 ms")
        if CommandLine.arguments.count > 3 {
            let application = NSApplication.shared
            application.setActivationPolicy(.accessory)
            let view = NSHostingView(rootView:Dashboard(model:model))
            let bounds = NSRect(x:0,y:0,width:1060,height:730)
            let window = NSWindow(contentRect:bounds,styleMask:[.borderless],backing:.buffered,defer:false)
            window.contentView = view
            for (index,page) in Page.allCases.enumerated() {
                model.page = page
                _ = RunLoop.main.run(mode:.default,before:Date().addingTimeInterval(0.12))
                view.layoutSubtreeIfNeeded(); view.displayIfNeeded()
                let bitmap = view.bitmapImageRepForCachingDisplay(in:bounds)!
                view.cacheDisplay(in:bounds,to:bitmap)
                let png = bitmap.representation(using:.png,properties:[:])!
                try png.write(to:URL(fileURLWithPath:CommandLine.arguments[3]+"-\(index).png"))
                precondition(png.count > 3000)
            }
        }
        print("Native client verified: packaged engine, 20 checks, 5 cities, stop, settings, export and timing decoding.")
    }
}
