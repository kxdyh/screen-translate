# 屏幕翻译

适用于 Windows x64 的屏幕选区翻译工具。它通过全局快捷键截取可移动、可缩放的置顶选区，识别文字后把译文显示在选区上方。

## 使用

按下方步骤打包，双击输出的 `ScreenTranslate.exe` 打开选框。运行需要 [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)。

1. 拖顶部的「屏幕翻译」移动选框，拖白框的边或角调整大小。框内可以继续点击和滚动原应用。
2. 按 **Ctrl + Alt + T** 识别并翻译一次。也可以点顶部的快捷键按钮触发。
3. 译文显示在选框上方，较长结果可滚动或复制。如果选框贴近屏幕顶边、上方空间不足，结果面板会改在下方或贴在屏幕边缘。

拖动或缩放选框时，识别进度和已显示的译文会随选框移动。再次触发翻译时会截取调整后的选区。

在「设置 → 翻译服务」中选择「Google 翻译」或「必应翻译」，点击「保存」后，下次按快捷键就会使用选好的服务，重启后也会沿用。默认使用 Google 翻译并译为简体中文。设置中还可以更换快捷键、选择目标语言和填写 OCR.Space 密钥。关掉工具时会记住选框的位置和大小。

## 云端识别和翻译

- OCR.Space 使用免费 Engine 2。程序内置共享试用密钥供直接试用，日常使用可以申请个人免费密钥并填入设置。免费方案有调用额度。[OCR.Space API 文档](https://ocr.space/ocrapi)、[申请个人免费密钥](https://ocr.space/ocrapi/freekey)
- 两种翻译服务都使用各自网页版的免密钥接口，并自动检测原文语言。遇到限流或连接问题，可以切换服务后重试，也可以从面板复制已识别的原文。[Google 翻译](https://translate.google.com/)、[必应翻译](https://cn.bing.com/translator)
- 快捷键触发后，程序将选区截图发给 OCR.Space，并将识别文字发给当前选择的翻译服务。截图与文字保存在本次运行的内存中。选区和偏好保存在 `%LOCALAPPDATA%\ScreenTranslate\settings.json`，其中包括填写的 OCR 密钥。
- 程序压缩较大的截图、复用网络连接，并缓存最近的 OCR 和翻译结果。重复识别相同画面时可直接使用缓存。

## 从源码打包

在装有 .NET 10 SDK 的 Windows 电脑上，从仓库根目录运行以下命令。生成的单文件程序位于 `运行版/ScreenTranslate.exe`。

```powershell
dotnet publish .\src\ScreenTranslate.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o .\运行版
```

## 许可证

[MIT](LICENSE)
