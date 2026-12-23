# MitmDesk 1.1

MitmDesk 是一个 Windows 桌面启动器。双击后，它在后台启动本机的 `mitmweb`，用 WebView2 在独立窗口中显示原版抓包页面。启动时无需打开 CMD，也不会新建浏览器标签页。

[下载 Windows x64 压缩包](https://github.com/520liyangzi/LargeMitmProxy/archive/refs/heads/main.zip) · [使用说明与常见问题](使用说明.txt) · [源码](src)

## 快速使用

需要 Windows 10 或 11 x64、[mitmproxy](https://mitmproxy.org/)、[.NET Framework 4.8](https://dotnet.microsoft.com/en-us/download/dotnet-framework/net48) 和 [WebView2 Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/)。仓库中包含未签名的启动器、配套 DLL 和源码。请先在本机安装 mitmproxy。

1. 如果原来的 mitmweb 正在运行，先保存需要的抓包记录并停止旧实例，避免端口冲突。
2. 完整解压，保留 `MitmDesk.exe.config` 和 `lib` 文件夹，双击 **MitmDesk.exe**。
3. 如果程序没有自动找到 mitmweb，请手动选择原来的 `mitmweb.exe`。选择会保存在当前 Windows 用户的本机目录中。

使用同一账户和原来的 mitmproxy 配置目录时，模拟器通常可沿用之前的代理设置与 CA 证书。程序不修改系统代理，也不自动安装证书。管理页面仅监听 `127.0.0.1`，代理端口沿用 mitmproxy 配置。

> **调试配置**  
> 默认沿用 `--ssl-insecure`，会跳过上游服务器 TLS 证书校验。请仅在受控测试环境使用。在 [MitmDesk.exe.config](MitmDesk.exe.config) 中将 `sslInsecure` 设为 `false`，重新启动即可恢复校验。

## 常用操作

| 操作 | 效果 |
| --- | --- |
| 按住 Ctrl 双击程序 | 启动代理前选择 Python 脚本 |
| Ctrl + Shift + S，或右键单击标题栏选择“脚本管理” | 添加、勾选和排序脚本 |
| 按住 Shift 双击程序 | 重新选择 mitmweb.exe |
| 最小化 | 保持代理和抓包运行 |
| 再次双击程序 | 调回现有窗口 |
| 关闭窗口 | 停止本次启动的代理，请先保存需要的抓包记录 |

### 加载 Mock 或请求修改脚本

在“脚本管理”中点击“添加脚本…”，选择可信的 `.py` 文件并勾选。启动器会记住路径和顺序，每个勾选项对应一个 `-s` 参数。例如选择两个文件后，实际启动命令相当于下面这一行。

```bat
mitmweb --ssl-insecure --no-web-open-browser --web-host 127.0.0.1 -s "D:\Mock Scripts\a.py" -s "D:\Mock Scripts\b.py"
```

- **修改脚本内容**时，保存文件后由 mitmweb 自动重载。可以发送一条新请求验证。
- **调整脚本列表**时，可选“下次启动生效”或“保存并重启”。重启会清空未保存的抓包记录。
- **已有配置**中如果设置了 `scripts`，mitmweb 12.3.2 会优先使用本次命令行传入的脚本列表。取消所有勾选并重启即可恢复原配置。

## 本地构建和测试

在 Windows 上运行 [src/build-local.cmd](src/build-local.cmd)。它使用 .NET Framework 4.8 的 C# 编译器和仓库中的 WebView2 组件，在仓库根目录生成 `MitmDesk-local.exe` 和对应的配置文件，保留原有程序。

[src/tests](src/tests) 包含 C# 检查和使用本机回环地址的 Python 集成测试。已在 Linux 下对 mitmweb 12.3.2 验证登录、实时抓包、Mock、脚本加载顺序、请求头修改、热重载和端口释放。Windows 原生窗口、隐藏控制台及关窗回收仍需真机验证。

WebView2 组件的许可与第三方声明见 [LICENSE](docs/LICENSE.txt) 和 [NOTICE](docs/NOTICE.txt)。
