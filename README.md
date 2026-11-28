# YTranslate

轻量 Windows 桌面翻译器。支持 DeepSeek 和兼容 OpenAI Chat Completions 的服务；可翻译输入文本或屏幕选区。

## 截图

| 输入与文档翻译 | 截图翻译遮罩 |
| --- | --- |
| ![文本翻译](docs/screenshot-text.png) | ![截图翻译](docs/screenshot-veil.png) |
| ![文档翻译](docs/screenshot-docs.png) | |

## 目录结构

```
Build.ps1            编译脚本(调用系统 csc)
src/                 全部 C# 源码
assets/              应用图标(ico + svg 原稿)
docs/                设计文档与界面截图
build/               编译输出(gitignore,不入库)
LICENSE  README.md   许可证与说明
```

## 下载

不想编译：到 [Releases](https://github.com/yin52133/YTranslate/releases) 下载 `YTranslate.exe`,Windows 10/11 x64 免安装,双击即用。

## 环境

这不是 Python 项目,**没有 uv / requirements.txt**。它是 C# WinForms 单文件程序,编译和运行只用 Windows 自带组件,无任何第三方依赖：

- 运行:Windows 10/11 x64(自带 .NET Framework 4.8 和 OCR 引擎)
- 编译:同上的系统 + Windows 自带 PowerShell 5.1

## 使用

1. 双击 `YTranslate.exe`。打开右上角齿轮，填写 API Key；默认地址是 `https://api.deepseek.com`。
2. 点击「获取模型」，选择模型后保存；也可手动输入模型 ID。设置里可更改截图快捷键、思考级别、润色程度，并可选择在登录 Windows 时最小化启动。
3. 「文本翻译」页左侧输入，右侧读译文，译文逐字流式出现；按 `Ctrl+Enter` 直接翻译。两侧语言默认自动（主要为中文的原文翻成英文，其他原文翻成简体中文），中间的圆形按钮交换两侧语言。`Ctrl+Tab` 在标签页间切换。
4. 切换到「文档翻译」页，选择或拖入 txt、docx、pdf 文档：载入后预览原文，点击「翻译文档」并确认字数后分组并行翻译，完成后点「保存译文」。txt 译文保存为文本；docx 译文写回 docx 文档并保留原格式（标题、列表、表格、图片和样式不变，译文沿用每段首个文字块的样式）；pdf 经系统渲染和本机 OCR 提取文字，输出为 docx 文档（保留段落，不含原排版），效果取决于扫描质量。
5. 点击「截图翻译」或按全局截图快捷键（默认 `Ctrl+Alt+T`），拖动框选。选区上会盖半透明黛绿遮罩，译文逐字写在遮罩上并自动调整高度；右上角圆形按钮复制或关闭，Esc 或点击遮罩外也可关闭。未填写 Key 时，截图快捷键不会打开设置。
6. 主窗口右上角 × 默认收起到 Windows 系统托盘，截图快捷键仍可用。右键托盘图标可截图翻译或退出，双击恢复窗口；看不到图标时，点任务栏右下角的 `^`。也可在「设置 → 点 × 时」改成「退出程序」。

截图 OCR 使用已安装的 Windows 语言包。若识字失败，尝试在主窗口明确选择原文语言，并在 Windows 设置中安装相应语言的 OCR 功能。

## 构建

在项目目录执行(一条命令,csc 来自系统 .NET Framework):


```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1
```

生成 `build/YTranslate.exe`（输出目录已被 gitignore,不入库）；加 `-Run` 可直接启动。模型请求内核不引用 Windows 桌面 API，但目前只有 Windows 应用可构建。

## 隐私

API Key 由 Windows 当前用户的 DPAPI 加密，保存于 `%LOCALAPPDATA%\YTranslate\settings.json`；不进入源码或构建产物。不要把设置文件提交到仓库。截图不保存、不上传；只有识别出的选区文字会发往已配置的模型服务。

[设计文档](docs/DESIGN.md) · [MIT License](LICENSE)
