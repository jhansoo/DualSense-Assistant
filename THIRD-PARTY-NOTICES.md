# 来源与第三方组件

- **OneUI SESL 四点加载动画**移植自 OneUIProject 的 SESL 进度指示器资源，用于主界面和运行库安装窗口。版权、Apache-2.0 许可和上游说明见 `Licenses/OneUI-PROGRESS-NOTICE.txt`。[上游资源](https://github.com/OneUIProject/oneui-core/tree/8c7734aeb9c89cdd74f814e96952709515370142/appcompat/src/main/res)


- 蓝色 DualSense Assistant 图标由用户提供。`Assets/App.ico` 和 `Assets/AppIcon.png` 为同一图标的 Windows 适配资源。
- **DS5Dongle 固件**，版权所有 © 2026 awalol。MIT 许可及版权声明的原文保留在 `Licenses/DS5Dongle-LICENSE.txt`。Windows 应用实现了该固件公开的 USB HID 配置协议，电量字段和光条报文参照上游定义。[固件参考源代码](https://github.com/awalol/DS5Dongle/tree/f00b2f738548f6a48a894282eca1c9588cd43907)
- **DS5Dongle 网页配置工具**，维护者 awalol。Windows 界面依据网页功能重新实现，使用 WinUI 3 控件与独立的 C# 实现。参考提交未发现明确许可证，网页素材和说明的授权状态需要进一步确认。[网页功能参考源代码](https://github.com/awalol/ds5dongle-config-web/tree/4474e6f7e1d5c6a3886aaf81ddafa21ee2d2a398)
- **DualSense Tester 手柄示意图**，版权所有 © 2023 Xuezhou Dai (daidr)。原始 MIT 许可见 `ARTWORK-LICENSE.txt`。图形从 DS5Dongle 网页 0.8 版的适配稿移植，调整了默认线条颜色和静态图层，由 WinUI 提供交互热区。[示意图原项目](https://github.com/daidr/dualsense-tester) · [网页 0.8 版适配稿](https://github.com/awalol/ds5dongle-config-web/tree/74cc20f5cc4f4c4813e5a01856188bb4e134db96/src/assets)
- **PS 键图形**从上述 DualSense Tester 示意图中的 PS 路径裁出。PlayStation 标志归 Sony Interactive Entertainment 所有。
- **DualSense 扳机效果报文参考**。调试页的区段、阻力和震动参数依据 Nielk1 公开的扳机效果格式实现。[DualSense 扳机效果格式](https://gist.github.com/Nielk1/6d54cc2c00d2201ccb8c2720ad7538db)
- **Microsoft .NET 10 桌面运行时**。由系统提供，许可与第三方声明见 `Licenses/dotnet`。[.NET 运行时源代码](https://github.com/dotnet/runtime)
- **System.Drawing.Common**。由 .NET 10 桌面运行时提供，用于绘制通知浮层。绘图组件及其依赖的许可与第三方声明见 `Licenses/dotnet-drawing`。[.NET Windows 桌面库源代码](https://github.com/dotnet/winforms)
- **NAudio.Core 和 NAudio.Wasapi 2.2.1**，版权所有 © 2020 Mark Heath。用于读取 Windows 播放音频。MIT 许可见 `NAudio-LICENSE.txt`。[NAudio 源代码](https://github.com/naudio/NAudio)
- **Windows App SDK 2.7.0 与 WinUI 3**。由系统安装的 Windows App Runtime 提供本机运行时，许可与第三方声明见 `Licenses/windows-app-sdk`。[Windows App SDK 源代码](https://github.com/microsoft/WindowsAppSDK)
- **Nefarius.ViGEm.Client 1.21.256 与附带的原生 ViGEmClient**，版权所有 © Benjamin Höglinger-Stelzer 与 Nefarius Software Solutions e.U.。MIT 许可见 `ViGEm-LICENSE.txt`。ViGEmBus 内核驱动由用户单独安装。[ViGEm.NET](https://github.com/nefarius/ViGEm.NET) · [ViGEmClient](https://github.com/nefarius/ViGEmClient)
- **DualSense 蓝牙 HID 报文参考**。蓝牙报告编号、校验和与指示灯字段依据公开的设备协议实现。[Linux PlayStation HID 驱动](https://github.com/torvalds/linux/blob/master/drivers/hid/hid-playstation.c)
- 电量悬浮窗的界面由本项目实现，提示声音使用用户的 Windows 系统通知声。
- **Microsoft.Win32.SystemEvents**。由 .NET 10 桌面运行时提供，MIT 许可和第三方说明见 `Licenses/dotnet-drawing`。[源代码](https://github.com/dotnet/winforms)
- **Microsoft Edge WebView2 SDK 1.0.3719.77**。WinUI 的传递依赖，应用界面使用原生控件。SDK 组件的许可及声明见 `Licenses/webview2`。[官方文档](https://learn.microsoft.com/microsoft-edge/webview2/)
- **Microsoft Windows SDK .NET 绑定 / C#/WinRT**。Windows SDK .NET 绑定用于从 C# 调用 Windows Runtime API。C#/WinRT 项目使用 MIT 许可。[C#/WinRT 源代码](https://github.com/microsoft/CsWinRT) · [Windows SDK 绑定包](https://www.nuget.org/packages/Microsoft.Windows.SDK.NET.Ref/10.0.22621.57)
- **ViGEmBus** 是可选的第三方驱动，由用户单独安装，使用 BSD 3-Clause 许可。[项目与许可证](https://github.com/nefarius/ViGEmBus)
- **FH-DualSense-Enhanced** 是游戏库推荐的独立项目。[项目主页](https://github.com/piereacy/FH-DualSense-Enhanced)
- **Gamepadly SDK**。调试页的 DualSense 震动试播使用 [Gamepadly 触觉预设](https://github.com/gamepadly/gamepadly-sdk/blob/63313208ed42780124124aa80c3a34909735f1df/src/haptics/presets.ts) 的频率和时长参数，由本应用生成双声道波形。© 2026 Gamepadly，MIT 许可见 `Licenses/Gamepadly-MIT.txt`。
- **游戏封面**来自 Steam 下载缓存、Valve 的图片服务器或本机 Xbox / Microsoft Store 游戏资源，名称、图像与商标归各自权利人所有。[Steamworks 封面文档](https://partner.steamgames.com/doc/store/assets)
- **独立安装程序生成器**使用 Windows Forms、.NET 和 NSIS 3.11。生成器目录附带 .NET 与 Windows Forms 许可和 NSIS 原始 `COPYING` 文件。[Windows Forms 源代码](https://github.com/dotnet/winforms) · [NSIS 源代码与文档](https://nsis.sourceforge.io/)
