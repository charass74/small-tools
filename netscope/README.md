# NetScope 网络体检 1.4.0

NetScope 可以对比多个检查站返回的公网 IP，查看 DNS 解析器出口、TCP/TLS、UDP 和五座城市的延迟。软件根据公开地址库、BGP 宣告和两份名单给出满分 100 的评分、地址归属、网络类型和建议。

## 从源码启动浏览器版

仓库提供 Windows、macOS 和浏览器版源码。使用 Python 3.9 或更新版本，在 `netscope` 文件夹打开终端，按系统选择一条命令。

| 平台 | 命令 |
| --- | --- |
| Windows | `py -3 -E -s -B src/netcheck.py` |
| macOS 或 Linux | `python3 -E -s -B src/netcheck.py` |

浏览器会自动打开本机面板。按 Ctrl+C 可停止服务。请勿分享终端显示的完整访问链接，其中包含当次会话的凭证。[浏览器版使用指南](packaging/Guide.txt) 中的双击启动脚本适用于打包后的目录。

## Windows 客户端

先按照下方的「源码与构建」生成安装程序。

双击 **NetScope-1.4.0-Windows-Setup.exe** 即开始安装。桌面和开始菜单会各出现一个 NetScope 快捷方式。程序使用 Windows Forms，支持已安装 .NET Framework 4.7.2 或更新版本的 Windows 10 / 11。安装可离线完成。

本地构建的安装程序没有数字签名，请核对源码与构建来源。

安装目录为 `%LOCALAPPDATA%\Programs\NetScope`。桌面位置由 Windows 提供，支持重定向的桌面。再次运行安装程序会修复客户端和快捷方式，旧版本会直接升级到 1.4.0。可在「设置 → 应用 → 已安装的应用」卸载。安装只作用于当前用户。

## 使用

左侧竖栏切换「网络概览」「IP 评分」「城市延迟」「检测明细」，也可按 Ctrl+1 至 Ctrl+4（Mac 为 ⌘1 至 ⌘4）。在「网络概览」点击「开始体检」，仪表盘上每段弧代表一项检查，点击弧段会跳到对应的明细。如果网络分流产生多个出口，可在出口地址旁的菜单切换。在「检测明细」双击检查站可查看详情。顶栏可在浅色与深色外观之间切换。DNS 比对使用你填写的预期递归出口 IP 或 CIDR。公网 IP 与递归解析器可能不同，范围外样本需要结合服务商资料核对。

在「IP 评分与建议」查看每项依据。Spamhaus DROP、blocklist.de、AS 归属和国家或地区一致性分别占 45、25、20、10 分。资料缺失时显示可确认的分数区间。X 和 TikTok 显示官方网页入口的实际 HTTP 响应，账号权限、内容播放和发帖需到对应 App 核实。

在「城市延迟」选择 IPv4 或 IPv6 后测量上海、东京、华盛顿特区、旧金山和伦敦。每个测点各取三次 ICMP、TCP 443 和 TLS 样本，双击城市可看单次耗时。测量从运行软件的设备发起，路径会受系统路由与 TUN 影响。点击回测后会先弹出确认框，确认后才会将本轮所选公网出口提交给 Globalping，查询各城市探针到该 IP 的 ICMP 延迟。测量记录可公开查询。导出的 JSON 含公网 IP 与 DNS 样本。

## 1.4.0 更新

- 三个版本换用同一套界面：极光背景、磨砂玻璃卡片、按检查分段的环形仪表盘和评分环。
- 新的启动动画：光线汇聚、标志描出脉冲，再从标志处展开进入主界面。系统关闭动画效果（Windows「显示动画」、macOS「减弱动态效果」、浏览器 prefers-reduced-motion）时直接进入主界面。
- 检测时仪表盘有扫描、环绕光点和结果涟漪，完成时有一次光波；数字逐步计数，出口 IP 有解码效果；浅色和深色外观以圆形展开切换（Mac 为淡入淡出）。
- 网页版回测前也会先确认，避免误把出口 IP 提交给 Globalping。
- Windows 城市延迟的 TLS 颜色按握手往返折算，不再用 ICMP 的阈值误标为偏慢；DNS 说明不再重复列出相同地址。
- 本机服务返回异常数据时，网页版显示明确的错误提示；Mac 客户端在引擎忙时选择出口，评分请求会排队，不再丢失。
- Windows 安装程序和客户端内嵌应用清单与版本信息。之前用 Mono 构建时清单没有写入，系统可能把安装程序当作旧式安装程序并要求管理员权限；现在按当前用户直接安装。

## 源码与构建

- `windows/` 是 Windows Forms 客户端及 .NET 网络检测实现。
- `mac/` 是 SwiftUI/AppKit 客户端和原生 HTTPS 实现。
- `src/` 是共用的检查站目录、Python 诊断引擎和便携版界面。
- `packaging/` 包含各平台的构建脚本与说明，`tests/` 包含回归及安装验证脚本。

在装有 Python 3.9+ 和 .NET Framework 4.8 的 Windows 构建机上，从工程目录执行：

```powershell
py -3 packaging/windows/build.py
py -3 tests/check_windows_package.py
```

两个发行文件会出现在 `release/`。构建默认使用系统 C# 编译器。可用 `NETSCOPE_CSC` 指定兼容的编译器路径，`NETSCOPE_FRAMEWORK_REFS` 指定 .NET Framework 引用程序集目录。安装器内嵌客户端和 Windows Installer 安装数据。在新的 Windows 测试用户中可运行 `tests/Check-WindowsInstall.ps1` 验证安装、启动、快捷方式修复和卸载。

macOS 构建需要 Xcode 命令行工具、Pillow 和独立 arm64 CPython 3.12，不必安装完整的 Xcode。新版 SDK 把 SwiftUI 的 `@State` 做成了宏，宏插件只随 Xcode 提供，所以界面代码用显式的 `State` 存储代替这个属性，新代码也请沿用。可设置 `NETSCOPE_PYTHON_ROOT` 指定解释器目录，运行 `python3 packaging/build.py --mac-only`。许可与运行环境说明见 `packaging/Runtime-notices.txt`。工程 ZIP 包含源码和构建配置，第三方编译工具按平台安装。
