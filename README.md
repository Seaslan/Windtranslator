# Windtranslator

[简体中文 (zh-CN)](#中文) | [English (en-US)](#english)

## 中文

风译（英文名 Windtanslator）是一款基于 WinUI 3 的 Windows 桌面翻译工具，支持云端 API、AI 和本地翻译。界面支持简体中文和英文，首次启动跟随 Windows 系统语言（中文系统使用中文，其他语言使用英文）。可在“设置 > 外观 > 界面语言”选择跟随系统、简体中文或 English，重启应用后生效。窗口及关于页面使用对应语言的名称；Windows 开始菜单中的名称跟随系统显示语言。

### 功能

- 多种翻译方式：API 翻译、AI 翻译和本地翻译
- 云端服务商：DeepSeek、千问、Kimi、智谱，以及本地 OpenAI 兼容服务（例如 Ollama、LM Studio）
- 预置模型：DeepSeek `v4-flash` / `v4-pro`，千问 `qwen3.7-plus` / `qwen3.7-flash` / `qwen3.7-max`
- API Key 由用户手动输入，可按模型分别管理，并可选择保存到 Windows 凭据库
- AI 翻译支持提示词风格、补充提示词，以及解释、读音和词性选项
- 图片翻译：可配置接口地址和多个图片模型，使用视觉模型识别并翻译图片文字
- 文件翻译：支持 TXT、Markdown、CSV/TSV、JSON/XML、HTML、日志与配置文件、SRT/VTT 字幕、DOCX 和 ODT；可选择或拖入一个文件（最大 5 MB），预览提取的文本，再使用 API、AI 或本地模式翻译。文档仅提取正文，字幕去除时间轴，译文导出为 TXT，不保留原文件排版
- 本地翻译：支持 OpenAI 兼容接口，也支持 Mozilla Translations（Bergamot）模型
- 语音输入：Windows 语音识别
- 语音输出：Windows 文本转语音
- 选中翻译：在源文本或译文中选中文字后，右键选择“翻译选中文本”，或按 `Ctrl+T`；选中译文时会反向翻译并只替换选中部分
- 收藏：点击主页的星形按钮收藏当前源文本和译文，再次点击取消收藏
- 离线词典：在“设置 > 词典”导入 ECDICT CSV、SQLite 或 StarDict（选择 `.ifo`，同目录保留 `.idx` 和 `.dict`，也支持压缩伴随文件）后，通过侧边栏查词，查看词库提供的音标、释义和词形变化；软件不附带词库
- 迷你窗口：窗口变窄时自动切换，高度足够时上下显示源文本和译文
- 设置自动保存到 `%LOCALAPPDATA%\Windtranslator\settings.json`

### 系统要求

- Windows 10 版本 1809（Build 17763）或更高版本
- .NET 10 SDK
- Windows App SDK 2.3.1
- Microsoft.UI.Reactor 0.1.0-preview.16（界面使用，实验性预览版，由 NuGet 自动还原）
- 支持 .NET 10 的 Visual Studio（使用 Visual Studio 构建时）

### 构建应用

在仓库根目录执行：

```powershell
dotnet build Windtranslator.slnx -p:Platform=x64
```

也可以在 Visual Studio 中打开 `Windtranslator.slnx`，选择 `Windtranslator (Package)` 配置运行。

项目提供 `x86`、`x64` 和 `ARM64` 配置。Mozilla Translations 本地引擎仅支持 `x64` 和 `ARM64`，因此使用本地模型时应选择对应的平台。

### 安装和更新 MSIX

侧载测试包包含 `.msix` 和同目录的 `.cer` 证书。首次安装前需在当前设备信任该证书，然后运行生成目录中的 `Add-AppDevPackage.ps1`，或直接使用 Visual Studio 生成的安装脚本。更新时必须保持包的名称、发布者和签名证书一致；如果设备上安装的是其他证书签名的包，应先卸载旧包或使用同一证书重新生成更新包。`x64` 和 `ARM64` MSIX 不能交叉安装。

### 构建 Mozilla Translations 运行库

`translator-cli.exe` 是 Mozilla Translations/Bergamot 原生推理引擎。运行库会随应用发布，但翻译模型不会打包进应用；模型由用户下载或选择本地目录。

构建运行库还需要：

- CMake，并加入 `PATH`，或通过 `-CMakePath` 指定 `cmake.exe`
- Git for Windows（脚本需要 Git Bash 和递归子模块）
- Visual Studio Installer 中的“使用 C++ 的桌面开发”工作负载
- vcpkg，以及对应平台的静态 OpenBLAS

先安装 OpenBLAS（默认使用 `%USERPROFILE%\vcpkg`；也可以设置 `VCPKG_ROOT`）：

```powershell
vcpkg install openblas:x64-windows-static
vcpkg install openblas:arm64-windows-static
```

从仓库根目录构建 x64 运行库：

```powershell
.\tools\Build-BergamotRuntime.ps1
```

确认 x64 构建成功后，可构建 ARM64 运行库：

```powershell
.\tools\Build-BergamotRuntime.ps1 -Architecture arm64
```

脚本会从 Mozilla Translations 获取源码和所需子模块，编译 `translator-cli.exe`，并将运行库写入 `Runtime\Bergamot\x64` 或 `Runtime\Bergamot\arm64`。项目文件会在构建和发布时自动复制这些目录中的文件。运行库构建不需要 Doxygen。

### 使用 Mozilla Translations 模型

在应用中打开“设置 > 本地翻译”，选择“Mozilla Translations 模型”

联网时，可在“设置 > 离线语言模型”获取 Mozilla 官方模型列表。应用会显示每个语言方向的模型大小，并将下载的模型保存到 `%LOCALAPPDATA%\Windtranslator\OfflineModels`。下载完成后可以直接使用或删除；断网时仍可使用和删除已下载的模型。

### 基本使用

1. 选择翻译模式、源语言和目标语言。
2. 在设置中选择服务商，输入 API Key，并确认模型和接口地址。
3. 点击“翻译”，然后复制译文或使用语音输出。
4. 只需翻译部分内容时，选中文字后右键选择“翻译选中文本”，或按 `Ctrl+T`。
5. 本地翻译可以使用 `http://localhost:11434/v1` 等 OpenAI 兼容接口，也可以切换到 Mozilla Translations 模型目录。

## English

Windtanslator (风译 in Chinese) is a WinUI 3 desktop translation tool for Windows. It supports cloud APIs, AI-assisted translation, and local translation. The UI supports Simplified Chinese and English, following the Windows language on first launch (Chinese for Chinese systems, English otherwise). Select System default, 简体中文, or English under Settings > Appearance > App language, then restart the app. Window titles and About use the selected language's app name; the Windows Start menu name follows the system display language.

### Features

- Translation modes: API, AI, and local translation
- Cloud providers: DeepSeek, Qwen, and local OpenAI-compatible services such as Ollama and LM Studio
- Preset models: DeepSeek `v4-flash` / `v4-pro`, and Qwen `qwen3.7-plus` / `qwen3.7-flash` / `qwen3.7-max`
- API keys are entered manually and can optionally be stored in Windows Credential Manager
- Custom additional instructions for AI prompts
- Configurable image translation endpoint and multiple vision models
- File translation: choose or drop one TXT, Markdown, CSV/TSV, JSON/XML, HTML, log/configuration, SRT/VTT, DOCX, or ODT file (up to 5 MB), preview its extracted text, then translate using API, AI, or local mode. Documents provide body text and subtitles omit timing; translations export as TXT without preserving the original layout
- Local translation through an OpenAI-compatible endpoint or Mozilla Translations (Bergamot) models
- Windows speech recognition for voice input
- Windows text-to-speech for voice output
- Selection translation: select text in the source or translation box, then right-click and choose “Translate selection”, or press `Ctrl+T`. A selection in the translation is translated back and only that part is replaced
- Favorites: click the star button on the home page to save the current source and translation; click it again to remove it
- Offline dictionary: import an ECDICT CSV, SQLite, or StarDict dictionary under Settings > Dictionary (select `.ifo` and keep the matching `.idx` and `.dict` alongside it; compressed companion files are also supported), then look up words from the sidebar with the phonetics, definitions, and word forms provided by the dictionary; no dictionary is bundled
- Mini window: switches on automatically when the window gets narrow, and shows source and translation stacked when it is tall enough
- Settings are saved automatically to `%LOCALAPPDATA%\Windtranslator\settings.json`

### Requirements

- Windows 10 version 1809 (Build 17763) or later
- .NET 10 SDK
- Windows App SDK 2.3.1
- Microsoft.UI.Reactor 0.1.0-preview.16 (used by the UI; an experimental preview restored automatically from NuGet)
- A Visual Studio version that supports .NET 10 when building from Visual Studio

### Build the application

Run this command from the repository root:

```powershell
dotnet build Windtranslator.slnx -p:Platform=x64
```

Alternatively, open `Windtranslator.slnx` in Visual Studio and run the `Windtranslator (Package)` configuration.

The project provides `x86`, `x64`, and `ARM64` configurations. The Mozilla Translations runtime supports only `x64` and `ARM64`, so use the matching platform when local model translation is required.

### Install and update MSIX

Side-loaded test packages include an `.msix` file and a matching `.cer` certificate in the same folder. Trust the certificate on the target device before the first installation, then run the generated `Add-AppDevPackage.ps1` script or the Visual Studio installation script. Updates must keep the same package name, publisher, and signing certificate. If the existing installation was signed with a different certificate, uninstall it first or publish the update with the original certificate. `x64` and `ARM64` MSIX packages are not interchangeable.

### Build the Mozilla Translations runtime

`translator-cli.exe` is the native Mozilla Translations/Bergamot inference engine. The runtime is included in application builds, but translation models are intentionally not bundled; users download them or select an existing model directory.

The runtime build also requires:

- CMake on `PATH`, or a path supplied with `-CMakePath`
- Git for Windows, including Git Bash for recursive submodule checkout
- The Visual Studio Installer “Desktop development with C++” workload
- vcpkg with static OpenBLAS for the target platform

Install OpenBLAS first (the script defaults to `%USERPROFILE%\vcpkg`; set `VCPKG_ROOT` to use another location):

```powershell
vcpkg install openblas:x64-windows-static
vcpkg install openblas:arm64-windows-static
```

Build the x64 runtime from the repository root:

```powershell
.\tools\Build-BergamotRuntime.ps1
```

After the x64 build succeeds, build the ARM64 runtime with:

```powershell
.\tools\Build-BergamotRuntime.ps1 -Architecture arm64
```

The script downloads the Mozilla Translations source and required submodules, builds `translator-cli.exe`, and copies the runtime to `Runtime\Bergamot\x64` or `Runtime\Bergamot\arm64`. The project file includes these directories in build and publish output. Doxygen is not required.

### Use Mozilla Translations models

In the app, open “Settings > Local translation”, choose “Mozilla Translations model”

When the network is available, open “Settings > Offline language models” to retrieve Mozilla’s official model catalog. The app shows the size of each language direction and stores downloaded models under `%LOCALAPPDATA%\Windtranslator\OfflineModels`. Downloaded models can be used or deleted later; when offline, already downloaded models remain available for use and deletion.

### Basic usage

1. Select a translation mode, source language, and target language.
2. Choose a provider in Settings, enter the API key, and confirm the model and endpoint.
3. Click “Translate”, then copy the result or use text-to-speech.
4. To translate only part of the text, select it and right-click “Translate selection”, or press `Ctrl+T`.
5. Local translation can use an OpenAI-compatible endpoint such as `http://localhost:11434/v1`, or a Mozilla Translations model directory.
