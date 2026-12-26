# DualSense Assistant

本项目是独立开发的第三方客户端，兼容 awalol 的 DS5Dongle。项目与 Sony Interactive Entertainment 或 DS5Dongle 作者没有官方隶属关系。

客户端代码采用 MIT 许可证。第三方组件、素材和原项目的版权声明及许可证见 THIRD-PARTY-NOTICES.md、ARTWORK-LICENSE.txt 和 Licenses 目录。商标和第三方素材由各自的权利人持有。


DualSense Assistant 1.4.4 使用 WinUI 3，支持通过 USB、Windows 蓝牙或 DS5Dongle 连接 DualSense 和 DualSense Edge。侧栏下方的「DS5 Dongle 附加功能」使用 awalol 维护的原版固件协议。[DS5Dongle 原项目](https://github.com/awalol/DS5Dongle)

Home 集中显示手柄的连接方式和电量，并可搜索软件功能。窄窗口会自动收起侧栏文字，可用侧栏顶部的按钮手动切换。

## 使用精简版

设置页底部显示应用名称和版本。「开源许可证」打开独立页面查看第三方组件、来源及许可证原文。

打开精简版时会检查系统的 .NET 10 桌面运行时、Windows App Runtime 2.7 和 Visual C++ x64 运行库。缺少时会从微软下载官方安装程序并验证签名。请完成出现的安装界面或 Windows 提示，安装成功后会自动打开应用。[.NET 10 下载](https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0) · [Windows App Runtime 下载](https://learn.microsoft.com/zh-cn/windows/apps/windows-app-sdk/downloads) · [Visual C++ 运行库下载](https://learn.microsoft.com/zh-cn/cpp/windows/latest-supported-vc-redist)

1. 在精简版目录中双击 `DualSense Assistant.exe`。请保留同目录中的应用依赖和许可证文件。
2. 在连接首页选择 USB 电缆、DS5Dongle 或 Windows 蓝牙直连。DS5Dongle 入口旁的问号打开配对教程。直连时，适配器专用设置呈灰色，鼠标悬停可查看需要的连接方式。Windows 蓝牙直连的触摸板和陀螺仪取决于设备是否提供完整输入报告。
3. 编辑反馈、音频、性能、电源、映射或快捷键。选择「应用」会更新适配器内存。「写入闪存」会应用当前草稿并发送保存命令。固件的 HID 协议没有返回闪存校验结果，应用会在命令后回读配置，确认设备仍响应。
4. USB 描述符相关设置在适配器重新枚举后生效。需要重连时，可在「Home」页点击「重连 USB」，然后重新连接设置会话。该操作会短暂中断手柄和 USB 音频。

启动时显示连接界面。点击「查找并连接」后，应用按连接类型筛选 HID 接口。DS5Dongle 模式使用适配器版本和配置报文校验设备。右键侧栏连接状态可断开软件会话。Windows 蓝牙直连时，「关闭 DualSense 控制器」通过 Windows 断开无线链路。USB 和当前支持的 DS5Dongle 固件需要手动关闭控制器。

## 网页与更新

「设置 → 应用更新」会在启动和运行期间检查 DualSense Assistant 的 GitHub 正式发布，并在后台下载通过 SHA-256 校验的安装包。未连接手柄时，也能从连接首页打开设置并手动检查。使用配套安装器安装的精简版会在安装前询问。选择「退出并安装」后，小窗口会显示校验和安装进度，无需再操作安装向导。更新成功后会自动重新打开应用。从源代码启动或使用免安装版本时，可打开下载文件夹手动处理。

发布应用更新时，请把项目文件的 `Version` 提高到新版本，使用对应的正式 Release 标签（例如 `v1.4.0`），并附上名为 `DualSense.Assistant_1.4.0-Setup.exe` 的 x64 安装程序。沿用安装包生成器中的显示名称 `DualSense Assistant`。直接打开新版安装程序时，检测到有已登记的旧版本会自动沿用其安装路径，并显示升级进度。无需附上免安装压缩包。

- 「Home → 网页配置工具」会在本机的 Chrome、Edge、Brave、Vivaldi、Opera 或 Chromium 中打开 [上游网页配置](https://ds5.awalol.eu.org/)。
- 「设置 → DS5 Dongle」中的自动检查更新默认开启。检测到新的正式固件时会显示提示，点击提示里的按钮可打开 [GitHub 发布页](https://github.com/awalol/DS5Dongle/releases)。连接正式版固件时会与其版本比较，其他情况下使用 v0.8.0 作为基准。

## 图形按键映射与说明

- 「按键映射」内可切换 DualSense 和 DualSense Edge 示意图。点击图上源键后，可以用下拉菜单指定输出，也可以点「在图上选择」再点击目标。右侧显示当前映射、单键恢复和已修改列表。修改先保留在草稿，应用或写入闪存时才更新设备。
- 反馈与音频、性能与电源的问号说明依据上游网页。低于 32 的音频缓冲在双包模式下会出现单包模式建议。[DS5Dongle 0.8 版网页](https://ds5-0.8.awalol.eu.org/#config)

## 电池与光条

- 设置会话连接后，左下角显示连接方式和手柄电量。百分比来自控制器报告，按固件提供的 10% 档位显示。
- 侧栏「电池」中的低电量、充电接入与拔出、断开连接弹窗、Windows 提示音、红色闪烁和玩家指示灯电量显示默认关闭。低电量阈值默认 20%，可用滑块设为 1% 至 100%，低电量弹窗和红色光条共用这一阈值。
- 自绘弹窗在当前活动屏幕右上方显示五秒，电量数字位于圆环中央。独占全屏游戏可能会盖住桌面悬浮窗。在「电池」打开「使用 Windows 通知」可改用系统通知，横幅和通知历史由 Windows 管理。
- 红色闪烁会写入手柄光条颜色，结束时会尝试恢复参考固件的默认颜色。游戏也可写入光条，可能覆盖显示。软件需要保持运行，并在可用的配置会话中接收手柄报告。
- 侧栏「光条」包含常亮、呼吸、闪烁、霓虹循环和关灯。动画周期可调。检测到全屏应用或已知前台游戏时暂停自定义光条，启用的低电量红色提醒优先。

## 调试

- 连接设备后进入侧栏「调试」即可查看按键高亮、摇杆和 L2/R2 行程、最多两个触摸点，以及陀螺仪三轴曲线和加速度计读数。显示的是设备上报的数据，因此已应用的按键映射也会反映在图中。陀螺仪和加速度计使用原始值。
- 「震动与自适应扳机」支持独立调节左右马达和普通震动的时长。扳机阻力、震动和段落感可持续试播。可以允许失焦后继续播放，暂停、离开调试页或退出程序仍会清除效果。

## 触摸板

总开关默认关闭。打开总开关后，按 PS 键切换鼠标模拟。滑动触摸板移动光标，单指物理按下为左键，双指物理按下为右键。按住触摸板并滑动可以拖动。指针灵敏度默认 35%。DS5Dongle 模式下请保留 PS 键和触摸板按键的原始映射。

## 体感音乐

连接带有兼容 HID 输出的手柄后，可在侧栏「体感音乐」开启此功能，默认关闭。应用以事件驱动方式读取 Windows 默认播放设备的混合声音。音频在本机实时处理，强度可调。手柄调试试播和虚拟手柄的游戏震动优先。

USB 直连或通过 DS5 Dongle 时，如果 Windows 为同一手柄提供四声道播放输出，应用会将不同的左右波形发送到手柄的触觉声道。Windows 默认播放设备需要使用另一台设备，例如电脑扬声器或耳机。在「Home」或「体感音乐」点击「启用四声道」会为当前手柄设置四声道，并开启前置和环绕扬声器的全音域选项。应用会读回确认这些设置。请关闭并重新打开 Windows 扬声器配置向导查看结果，已启动的游戏可能需要重启。若设置失败，也可在 Windows 的声音控制面板运行 `mmsys.cpl`，在「播放」里选择手柄的音频设备并配置扬声器。蓝牙直连或四声道输出不可用时，应用使用低延迟普通震动。音频页显示当前采用的方式。

## 游戏库

「设备」下方的「游戏库」会扫描 Steam、Epic Games、GOG、Xbox / Microsoft Store、Riot、Battle.net、Ubisoft Connect 的可识别游戏，以及 Windows 开始菜单中的游戏文件夹。也可从连接首页打开。点击游戏条目会用对应平台或安装路径启动。启动器可能要求登录、更新或再次点击开始。扫描只读取本机安装信息，可搜索或手动刷新。

游戏库使用封面卡片。Steam 优先读取本机缓存，必要时向 Steam 的图片服务器请求封面。Xbox / Microsoft Store 使用游戏随附的图片资源。没有可用图片时显示默认图标。

识别到《极限竞速：地平线》4、5 或 6 时，游戏库会推荐 FH DualSense Enhanced。点击「查看 FH-DualSense-Enhanced」可打开项目页面。[FH DualSense Enhanced](https://github.com/piereacy/FH-DualSense-Enhanced)

## 按键互换

「按键映射 → 交换 ○ 和 ×」更新 DS5Dongle 草稿，应用或写入闪存后生效。「兼容性 → 启用 Nintendo Switch 布局」同时交换 Xbox 360 模拟中的 A/B 和 X/Y。快捷键捕捉中，短按 ○ 可录入，长按约一秒取消。

## 虚拟手柄兼容性

「兼容性 → 模拟模式」默认关闭，可选择 Xbox 360 或 DualShock 4。切换时会先断开上一种虚拟手柄。DualShock 4 模式支持按键、摇杆、扳机、触控板和动作感应输入，后两项需要实体连接提供完整输入报告。两种模式均可转发游戏的双马达震动。游戏可能同时识别实体和虚拟手柄。需要单独安装归档项目发布的驱动，程序提供下载入口。[ViGEmBus v1.22.0](https://github.com/nefarius/ViGEmBus/releases/tag/v1.22.0)

「PS 键打开 Xbox Game Bar」可以独立开启。虚拟控制器开启时映射为 Xbox Guide 键。若 Windows 没有配置用 Guide 键打开 Game Bar，应用使用 Windows + G。

「兼容性 → 截屏与录屏」的 PS 键捕获默认关闭。开启后，松开 PS 键时根据按住时长判断操作。少于 0.6 秒截屏，0.6 至 3 秒（含两端）开始或停止录屏，超过 3 秒不触发捕获，以免长按关机时误操作。捕获优先于本应用的 PS 键鼠标切换、打开 Game Bar 以及虚拟控制器的 PS / Guide 键。使用 DS5Dongle 时，请保留 PS 键的原始映射。若固件的 PS 快捷键也有响应，可以在「性能与电源」关闭该选项。

在「捕获工具」中选择已启用的工具，并使用默认快捷键。文件由该工具保存。

| 捕获工具 | 截屏 | 开始或停止录屏 |
| --- | --- | --- |
| Xbox Game Bar | Win + Alt + Print Screen | Win + Alt + R |
| NVIDIA Overlay | Alt + F1 | Alt + F9 |

## 界面设置

「设置 → 语言与外观」支持简体中文（中国大陆）、正體中文（臺灣）、English、한국어、日本語、Tiếng Việt、Español、ไทย、粵語（香港）和 Français。可选系统、浅色或深色主题、自定义强调色及 Windows Acrylic 透明磨砂效果。

「关闭窗口后继续运行 DualSense Assistant」默认关闭。开启后，关闭窗口会隐藏到 Windows 系统托盘并显示运行提示。单击托盘图标可找回窗口，右键菜单可彻底退出。

## 固件范围

- 配置协议依据 DS5Dongle `f00b2f7` 和网页 `0.8.1` 分支 `4474e6f`，同时适配上游 v0.7.x 的旧配置布局与 v0.8.0 的映射、快捷键布局。界面按设备返回的布局显示支持的功能。
- 设备需要支持配置版本 5。v0.6.x 固件使用旧版配置工具。USB 标识相同的直连 DualSense 或 DualSense Edge 需要通过 DS5Dongle 固件报文校验才能进入配置会话。
- 1.5.2 完成了 Windows x64 编译和通知边缘的离屏检查。三种连接方式、实际桌面上的浮层、灯光、Xbox 驱动和试播留待实机验证。
- 1.6.0 完成 Windows x64 编译、合成音频分析和游戏安装记录的只读扫描。软件内的手柄操作、震动和游戏启动仍待实机验证。
- 1.7.0 完成 Windows x64 编译、合成声道与模拟 DualShock 4 报告的离线检查。端到端延迟、触感及游戏识别留待实机验证。

## 从源码构建

需要 Windows 11、.NET 10 SDK 和用于还原编译依赖的 NuGet 网络连接。项目默认发布 Windows x64 精简版，依赖系统运行库。

```powershell
dotnet publish .\DS5Dongle.Settings.csproj -c Release -r win-x64 -p:Platform=x64 -p:RuntimeIdentifiers=win-x64 -o .\publish
```

## 上游

- [DS5Dongle 固件参考提交](https://github.com/awalol/DS5Dongle/tree/f00b2f738548f6a48a894282eca1c9588cd43907)
- [DS5Dongle 网页 0.8 版](https://github.com/awalol/ds5dongle-config-web/tree/74cc20f5cc4f4c4813e5a01856188bb4e134db96)
- [DualSense Tester 手柄示意图](https://github.com/daidr/dualsense-tester)

固件项目的版权和 MIT 许可见 `Licenses/DS5Dongle-LICENSE.txt`。手柄图原始 MIT 许可见 `ARTWORK-LICENSE.txt`。依赖项和参照来源见 `THIRD-PARTY-NOTICES.md`。
