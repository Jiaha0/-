# 截图

微信退出后，继续按 `Alt+A` 截图。微信运行时，程序会自动让出这个快捷键，并暂停托盘里的截图入口。

**[下载 Windows x64 安装包](https://github.com/Jiaha0/-/releases/download/v1.1.1/QuickSnip-1.1.1-x64.msi)**　·　[版本说明和校验文件](https://github.com/Jiaha0/-/releases/tag/v1.1.1)

## 换电脑安装

1. 在 Windows 10 或 Windows 11 x64 上，下载 `QuickSnip-1.1.1-x64.msi`，双击并选择“安装”。
2. 保留“立即运行截图”，点击“完成”。程序会在任务栏右下角显示绿色图标。
3. 从托盘完全退出微信，按 `Alt+A` 框选，双击复制。重新打开微信后，快捷键交还给微信。

安装仅影响当前账户。程序默认随 Windows 登录启动，右击托盘图标可以关闭“开机自动启动”。开始菜单里的“截图”可以重新启动程序。

安装包未做代码签名。需要校验时，在下载目录运行 `Get-FileHash .\QuickSnip-1.1.1-x64.msi`，与同一版本的 `SHA256SUMS.txt` 对照。

![框选和标注界面示例](docs/preview.png)

## 常用操作

| 操作 | 快捷键或手势 |
| --- | --- |
| 框选或选择窗口 | 拖动，或单击高亮窗口 |
| 标注 | 使用选区旁的矩形、椭圆、箭头、画笔、马赛克和文字工具 |
| 复制 | 双击选区、回车或 `Ctrl+C` |
| 保存 PNG 或 JPEG | `Ctrl+S` |
| 贴在桌面上 | `Ctrl+T`，用滚轮缩放，双击关闭 |
| 撤销或重做 | `Ctrl+Z` 或 `Ctrl+Y` |
| 取消 | `Esc` |

## 切换和卸载

- 微信停在登录页或最小化到托盘时仍算运行中。程序在当前会话检测 `Weixin.exe` 和 `WeChat.exe`，不会关闭正在编辑的截图或贴图。
- 保持微信的截图键为 `Alt+A`。其他程序占用组合键时，本程序会定期重试。微信已退出时，也可以双击绿色托盘图标截图。
- 卸载前先右击托盘图标，选择“退出截图”。在 Windows 设置的已安装应用中卸载“截图”。自己另存的图片会保留。

本程序独立实现，不依赖微信组件。图片在本机处理，不联网或维护截图历史。系统剪贴板仍遵循 Windows 的同步和历史设置。暂不提供长截图、OCR 或翻译。

## 从源代码构建

使用 Windows x64 自带的 .NET Framework 4.x 编译器。构建安装包还需解压 [WiX 3.14.1 工具包](https://github.com/wixtoolset/wix3/releases/tag/wix3141rtm)。在仓库根目录运行 PowerShell。

```powershell
.\build.ps1 -AppOnly
.\tests\Test-Pause.ps1
.\build.ps1 -WixBin 'C:\Tools\wix314'
```

单独编译的程序在 `build\截图.exe`，安装包在 `downloads`。切换测试使用临时进程与备用热键，不操作微信。安装测试只在 GitHub 托管的 Windows 测试环境运行。
