import AppKit
import SwiftUI

final class NativeDelegate: NSObject, NSApplicationDelegate, NSMenuItemValidation {
    let model = ClientModel()
    private var window: NSWindow?

    func applicationDidFinishLaunching(_ notification: Notification) {
        Appearance.restore()
        installMenu()
        let view = NSHostingView(rootView:Dashboard(model:model, intro:true))
        // The dashboard runs edge to edge; the title bar stays for the window buttons only.
        let window = NSWindow(contentRect:NSRect(x:0,y:0,width:1180,height:800),
                              styleMask:[.titled,.closable,.miniaturizable,.resizable,.fullSizeContentView],
                              backing:.buffered,defer:false)
        window.title = "NetScope · 网络体检"
        window.titleVisibility = .hidden
        window.titlebarAppearsTransparent = true
        window.isMovableByWindowBackground = true
        window.minSize = NSSize(width:960,height:640)
        window.contentView = view
        window.isReleasedWhenClosed = false
        window.center()
        window.setFrameAutosaveName("NetScope.Native.Main")
        self.window = window
        window.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps:true)
        model.connect()
    }
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        window?.makeKeyAndOrderFront(nil); return true
    }
    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }
    func applicationWillTerminate(_ notification: Notification) { model.shutdown() }
    @objc private func startScan() { model.start() }
    @objc private func exportReport() { model.export() }
    @objc private func copySummary() { model.copyReport() }
    @objc private func showPage(_ sender: NSMenuItem) {
        guard Page.allCases.indices.contains(sender.tag) else { return }
        model.go(Page.allCases[sender.tag])
    }
    @objc private func chooseAppearance(_ sender: NSMenuItem) { Appearance.apply(["", "light", "dark"][max(0, min(2, sender.tag))]) }
    func validateMenuItem(_ menuItem: NSMenuItem) -> Bool {
        if menuItem.action == #selector(startScan) { return model.online && !model.busy && model.scan?.running != true }
        if menuItem.action == #selector(exportReport) || menuItem.action == #selector(copySummary) { return model.canExport }
        if menuItem.action == #selector(showPage(_:)) { menuItem.state = Page.allCases.firstIndex(of:model.page) == menuItem.tag ? .on : .off }
        if menuItem.action == #selector(chooseAppearance(_:)) {
            let mode = UserDefaults.standard.string(forKey:Appearance.key) ?? ""
            menuItem.state = ["", "light", "dark"].firstIndex(of:mode) == menuItem.tag ? .on : .off
        }
        return true
    }
    private func installMenu() {
        let bar = NSMenu()
        func add(_ title: String) -> NSMenu {
            let menu = NSMenu(title:title), item = NSMenuItem()
            item.submenu = menu; bar.addItem(item); return menu
        }
        let app = add("NetScope")
        app.addItem(withTitle:"关于 NetScope", action:#selector(NSApplication.orderFrontStandardAboutPanel(_:)), keyEquivalent:"")
        app.addItem(.separator())
        app.addItem(withTitle:"隐藏 NetScope",action:#selector(NSApplication.hide(_:)),keyEquivalent:"h")
        app.addItem(withTitle:"退出 NetScope",action:#selector(NSApplication.terminate(_:)),keyEquivalent:"q")
        let file = add("文件")
        file.addItem(withTitle:"开始体检", action:#selector(startScan),keyEquivalent:"r").target = self
        file.addItem(withTitle:"导出报告…",action:#selector(exportReport),keyEquivalent:"s").target = self
        let summary = file.addItem(withTitle:"复制摘要",action:#selector(copySummary),keyEquivalent:"c")
        summary.keyEquivalentModifierMask = [.command, .shift]; summary.target = self
        file.addItem(.separator())
        file.addItem(withTitle:"关闭窗口",action:#selector(NSWindow.performClose(_:)),keyEquivalent:"w")
        let edit = add("编辑")
        for (text, action, key) in [("撤销","undo:","z"),("剪切","cut:","x"),("复制","copy:","c"),("粘贴","paste:","v"),("全选","selectAll:","a")] {
            edit.addItem(withTitle:text,action:Selector(action),keyEquivalent:key)
        }
        let show = add("显示")
        for (index, page) in Page.allCases.enumerated() {
            let item = show.addItem(withTitle:page.rawValue, action:#selector(showPage(_:)), keyEquivalent:String(index + 1))
            item.tag = index; item.target = self
        }
        show.addItem(.separator())
        for (index, title) in ["跟随系统外观", "浅色外观", "深色外观"].enumerated() {
            let item = show.addItem(withTitle:title, action:#selector(chooseAppearance(_:)), keyEquivalent:"")
            item.tag = index; item.target = self
        }
        let windows = add("窗口")
        windows.addItem(withTitle:"最小化",action:#selector(NSWindow.performMiniaturize(_:)),keyEquivalent:"m")
        windows.addItem(withTitle:"缩放",action:#selector(NSWindow.performZoom(_:)),keyEquivalent:"")
        NSApp.windowsMenu = windows; NSApp.mainMenu = bar
    }
}

@main
struct NetScopeMain {
    static func main() {
        let app = NSApplication.shared
        app.setActivationPolicy(.regular)
        let delegate = NativeDelegate()
        app.delegate = delegate
        withExtendedLifetime(delegate) { app.run() }
    }
}
