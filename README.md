# YTranslate

轻量 Windows 桌面翻译器。支持 DeepSeek 和兼容 OpenAI Chat Completions 的服务；可翻译输入文本或屏幕选区。

## 使用

1. 双击 `YTranslate.exe`。打开右上角齿轮，填写 API Key；默认地址是 `https://api.deepseek.com`。
2. 点击「获取模型」，选择模型后保存；也可手动输入模型 ID。设置里可更改截图快捷键、思考级别、润色程度，并可选择在登录 Windows 时最小化启动。
3. 左侧输入，右侧读译文；左下角按钮用于翻译和复制。两侧语言默认自动：主要为中文的原文翻成英文，其他原文翻成简体中文。
4. 点击「截图翻译」或按全局截图快捷键（默认 `Ctrl+Alt+T`），拖动框选。译文卡片可一键复制，点 × 或按 Esc 关闭。「设置」和 Git 图标无全局快捷键。未填写 Key 时，截图快捷键不会打开设置。
5. 主窗口右上角 × 默认收起到 Windows 系统托盘，截图快捷键仍可用。右键托盘图标可截图翻译或退出，双击恢复窗口；看不到图标时，点任务栏右下角的 `^`。也可在「设置 → 点 × 时」改成「退出程序」。

截图 OCR 使用已安装的 Windows 语言包。若识字失败，尝试在主窗口明确选择原文语言，并在 Windows 设置中安装相应语言的 OCR 功能。

## 构建

Windows 10/11 x64，使用 Windows 自带的 .NET Framework 4.8、PowerShell 和 OCR，无第三方运行依赖。在项目目录执行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1
```

生成 `YTranslate.exe`；加 `-Run` 可直接启动。旧程序正在运行时，可以用 `-OutputPath build/YTranslate.exe` 另存新版本。模型请求内核不引用 Windows 桌面 API，但目前只有 Windows 应用可构建。

## 隐私

API Key 由 Windows 当前用户的 DPAPI 加密，保存于 `%LOCALAPPDATA%\YTranslate\settings.json`；不进入源码或构建产物。不要把设置文件提交到仓库。截图不保存、不上传；只有识别出的选区文字会发往已配置的模型服务。

[设计文档](DESIGN.md) · [MIT License](LICENSE)
