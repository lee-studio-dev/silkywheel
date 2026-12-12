# SilkyWheel

轻量级 Windows 鼠标滚轮平滑滚动工具（C# / .NET Framework 4.8 / WinForms），体积不到 **100 KB**、免装额外运行环境，让普通有级滚轮在 Windows 7 / 10 / 11 上拥有接近高刷触控板般的丝滑滚动体验。

## 特性

- **临界阻尼弹簧模型（SmoothDamp）**：单格滚轮平滑起停，连续滚动速度自然叠加，中途反向立即丝滑转向不跳格，总位移精确无漂移。
- **多屏混合刷新率自适应**：实时识别光标所在显示器的真实刷新率（支持 60Hz / 75Hz / 120Hz / 144Hz / 165Hz / 180Hz / 240Hz+ 及双屏/多屏混刷，且自动响应显示器热插拔与系统刷新率变更），使用线程级高精度 `WaitableTimer` 绝对时间片推进，不常驻修改全局 `timeBeginPeriod(1)`。
- **全分辨率与高 DPI 适配**：支持 1080p / 2K / 4K 及多屏不同缩放比例（`PerMonitorV2`），滚动增量与屏幕分辨率解耦。
- **零卡顿输入链路**：`WH_MOUSE_LL` 回调全路径 `unsafe` 零分配、完全无锁入队，绝不阻塞鼠标指针；内置看门狗保护。
- **极低资源占用**：空闲时 **0% CPU**、**0% GPU**，滚动瞬间 CPU `< 0.5%`，私有内存约 **10 MB**。
- **按应用精细规则**：
  - **排除列表**：默认内置排除 `Snipaste.exe`（避免贴图缩放时步进过细不好控制大小）；支持从运行中程序勾选、浏览 `.exe`、手动输入及托盘一键开关；
  - **按应用自定义步长**：可为不同软件单独设置每格滚动像素（如浏览器慢一点、代码编辑器快一点）；
  - 兼容 UWP / 商店应用，规则为空时后台识别线程自动休眠。
- **全局开关快捷键**：支持自定义系统级热键（如 `Ctrl+Alt+S`），随时一键暂停/恢复平滑滚动，基于 Win32 `RegisterHotKey` 实现、零键盘钩子开销。
- **细节体验**：
  - 支持 `Shift + 滚轮` 横向平滑、反向滚动、连续快速滚动惯性加速；
  - 自动放行 `Ctrl + 滚轮`（页面缩放）与精度触控板细粒度滚动；
  - 暂停平滑时彻底卸载鼠标钩子，对系统零干扰。

## 系统要求与下载

- **操作系统**：Windows 7 SP1 / Windows 8 / Windows 10 / Windows 11（64 位）
- **运行环境**：系统自带的 **.NET Framework 4.8**（Win10 / Win11 均已内置，开箱即用；极少数未更新的老 Win7 如提示缺失，安装微软官方 .NET Framework 4.8 即可）

在 [Releases](../../releases) 页面按需选择下载：

| 文件 | 体积 | 说明 |
|---|---|---|
| **`SilkyWheel_Setup.exe`** | ~90 KB | **安装向导**：自选安装目录、可选快捷方式与开机自启，点击「开始安装」后才写入，支持系统「应用和功能」卸载 |
| **`SilkyWheel.exe`** | ~60 KB | **绿色单文件**：免安装、零外部 DLL，双击直接常驻系统托盘 |

> **关于 Windows SmartScreen 提示**：本软件为个人免费开源项目，未购买商业代码签名证书。首次下载双击时，Windows 可能会弹出「Windows 已保护你的电脑」提示，点击 **「更多信息」→「仍要运行」** 即可（也可自行从源码编译）。

> 静默安装参数（可选）：
> ```powershell
> .\SilkyWheel_Setup.exe /S "/INSTALLDIR=D:\Tools\SilkyWheel"
> ```

## 使用说明

- 启动后常驻系统托盘（蓝色滚轮图标）；
- **双击托盘图标**或右键 → **平滑设置…** 可调整滚动距离、动画时长、缓动强度、加速倍数与排除应用列表；
- 配置文件保存在 `%APPDATA%\SilkyWheel\settings.json`。

### 命令行参数

| 参数 | 说明 |
|---|---|
| `--selftest` | 运行自检（引擎数学、方向反转、排除匹配、配置读写、钩子安装等），日志输出到 `%TEMP%\silkywheel-selftest.txt` |
| `--trace` | 启用无锁诊断日志，滚动空闲或退出时输出事件时间线到 `%APPDATA%\SilkyWheel\trace.log` |
| `--uninstall` | 卸载已安装的 SilkyWheel（清理快捷方式、注册表与程序目录） |

## 从源码构建

需要 **.NET SDK** + **.NET Framework 4.8 Developer Pack**（Windows x64）：

```powershell
# 1. 编译绿色单文件版（输出到 publish\SilkyWheel.exe）
dotnet build src/SilkyWheel.csproj -c Release -o publish

# 2. 打包安装向导（输出到 dist\SilkyWheel_Setup.exe）
Copy-Item publish/SilkyWheel.exe setup/payload/SilkyWheel.exe -Force
dotnet build setup/SilkyWheel.Setup.csproj -c Release -o dist
```

## 已知限制

- 受 Windows UIPI 安全机制限制，普通权限运行的 SilkyWheel 无法向以**管理员身份**运行的窗口注入滚轮事件（此时会静默跳过，切回普通窗口即恢复）。
- 极少数只识别滚轮方向符号而不按增量比例滚动的老旧 Win32 控件可能滚得偏快，将其加入排除列表即可。

## 开源协议

基于 [MIT License](LICENSE) 开源。
