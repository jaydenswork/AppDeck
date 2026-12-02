# AppDeck 运行时改动

`scrcpy-appdeck.exe` 基于 scrcpy v4.1，许可证为 Apache-2.0。原始 `scrcpy.exe`、Android server、SDL 和 FFmpeg DLL 均保留未修改版本。

修改仅在输入处理：停用原有 MOD 组合键和 F11；根据 `APPDECK_INPUT_CONFIG` 指向的本地 INI 文件，将当前投屏窗口的滚轮转成音量键。没有全局键盘或鼠标钩子。连续滚动使用前沿触发，静默间隔达到设定值后才允许下一次。

## 构建客户端

准备 Python 3、Zig 0.14.1，以及解压后的以下源码／开发包：

- [scrcpy v4.1](https://github.com/Genymobile/scrcpy/archive/refs/tags/v4.1.tar.gz)，本次源码归档 SHA256：`537b2ade623cb94b6edddfa5c61bf0b0af21484aa8365ea2531b686ea573249a`。
- [SDL3 3.4.10 MinGW 开发包](https://www.libsdl.org/release/SDL3-devel-3.4.10-mingw.tar.gz)，SHA256：`39dd2ac370bf33d6332a21ed768d8d49c37cc6f3211d788ead765102722639a8`。
- [FFmpeg 8.1.2](https://ffmpeg.org/releases/ffmpeg-8.1.2.tar.xz)，SHA256：`464beb5e7bf0c311e68b45ae2f04e9cc2af88851abb4082231742a74d97b524c`。

将 SDL 和 FFmpeg 解压在同一目录，执行：

```powershell
python native/build-client.py --source C:/build/scrcpy-4.1 --deps C:/build/deps --zig C:/build/zig/zig.exe
```

脚本应用 `scrcpy-input.patch` 对应修改，使用 `appdeck_input.h`；链接本项目已有的官方 DLL，生成 `runtime/scrcpy/scrcpy-appdeck.exe`。本客户端只编译应用所需的 ADB 连接与 SDK 输入路径，未编译 USB AOA/OTG 路径；USB ADB 正常可用。

防抖测试：`zig cc native/test-wheel.c -o wheel-test.exe`，运行生成的程序。设置 `APPDECK_INPUT_CONFIG` 时，测试文件须包含 Enabled=1、WheelVolume=1、WheelQuietMs=500。

## Android 副屏排版

`DisplayLayout.java` 是 AppDeck 自有辅助程序，不安装 APK。通过 WindowContainerTransaction 将指定副屏的任务切换为自由窗口模式，再通过 resizeTask 的实际边界变化通知应用重新排版。ColorOS 上只更新任务配置或对相同边界调用 RESIZE_MODE_FORCED 不足以刷新实际应用窗口，因此用宽度 2px 的临时变化后立即设置最终尺寸。只在开始会话或任务布局变化时执行；首次排版完成后嵌入画面。

入口拒绝 displayId ≤ 0，只操作当时归属目标副屏的任务，不改主屏或全局旋转／兼容开关。每个会话使用独立临时 jar，结束后删除。首次调用附加 refresh 参数，后续尺寸一致的任务跳过。

```powershell
javac --release 8 -cp ANDROID_SDK/platforms/android-36/android.jar -d build-layout native/DisplayLayout.java native/TaskSession.java native/DisplayPower.java native/AppIcons.java
java -cp ANDROID_SDK/build-tools/36.1.0/lib/d8.jar com.android.tools.r8.D8 --min-api 30 --lib ANDROID_SDK/platforms/android-36/android.jar --output runtime/scrcpy/appdeck-layout.jar build-layout/DisplayLayout.class build-layout/TaskSession.class build-layout/DisplayPower.class build-layout/AppIcons.class
```

`DisplayPower.java` 只接受 displayId > 0、类型为虚拟屏且名称/唯一标识符合 scrcpy 的显示器。视频首帧迟迟未到达时，可通过按显示器请求电源状态恢复该副屏；不发送全局唤醒键，不改变手机主屏电源、锁定或系统超时设置。调用结果记录副屏与主屏的前后状态。

## 应用图标

`AppIcons.java` 在独立 shell 进程中使用 `com.android.shell` 的包上下文读取已知应用的公开图标资源，将 Drawable 渲染为 192 × 192 PNG，通过标准输出传回电脑。不安装 APK、不启动 Activity、不发送控制输入、不修改手机设置。客户端按设备身份缓存图标，七天后重新读取；缓存缺失或读取失败时使用字形占位图。临时 helper 在读取完成后删除。

## 原任务接管与后台归还

TaskSession.java 使用 shell 权限调用系统任务接口，不安装 APK。接管前记录当前用户、启动周期、显示器唯一标识、任务 ID 和原始窗口配置；已有任务通过临时空根容器跨屏移动，不重发启动 Intent。只有无运行任务时才使用 startActivityFromRecents；无最近任务时使用普通 NEW_TASK，禁用 MULTIPLE_TASK。

创建临时根容器时兼容三参数和四参数 `TaskOrganizer.createRootTask`，接管与归还共用同一适配方法。一加 15 / Android 17 当前固件实测仅公开三参数版本；接口不兼容时仍保留原任务和投屏会话，避免在任务未归还时销毁副屏。

归还时将任务通过本程序创建的空根容器移动到主屏底部，并解开容器；随后才恢复主屏窗口配置，最后删除空容器。不能先在横屏副屏恢复 fullscreen：实测 ColorOS 会因此遗留 Activity 绘制偏移。操作只删除本程序创建且确认为空的容器，不移除用户任务，不调用 force-stop。

正常关闭先执行 TaskSession release，把任务还到手机后台，成功后才退出 scrcpy。突然拔线时，scrcpy 创建虚拟屏时设置的 `DESTROY_CONTENT_ON_REMOVAL` 由 Android 执行，仍在副屏上的活动随副屏结束，未保存的页面可能丢失。

新会话在手机端记录副屏的移除策略。重连时，若原副屏已消失且未建立正常归还用的主屏容器，TaskSession 只清理会话记录。中断的正常归还继续处理已记录的容器。旧版会话依照原来的规则修复后台任务的窗口配置。

2.2 的 ResetDisplay.java / appdeck-reset.jar 保留供历史修复参考。
