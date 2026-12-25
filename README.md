# MitmDesk 1.6 · Windows 单文件版

MitmDesk 是一个 Windows 桌面启动器。双击并确认代理端口后，它在后台启动本机的 `mitmweb`，用 WebView2 在独立窗口中显示原版抓包页面。启动时无需打开 CMD，也不会新建浏览器标签页。

**[下载 MitmDesk.exe](https://github.com/520liyangzi/LargeMitmProxy/raw/refs/heads/main/MitmDesk.exe)** · [使用说明与常见问题](使用说明.txt) · [源码](src)

## 快速使用

需要 Windows 10 或 11 x64、[mitmproxy](https://mitmproxy.org/)、[.NET Framework 4.8](https://dotnet.microsoft.com/en-us/download/dotnet-framework/net48) 和 [WebView2 Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/)。已安装这些组件的电脑只需下载 **MitmDesk.exe**。程序复用本机的 mitmweb、脚本和证书，不附带 Python 或 mitmproxy。此 EXE 未做代码签名。

1. 若已有 MitmDesk 或 mitmweb 在运行，请先保存需要的抓包记录并退出旧实例，避免端口冲突。
2. 把 **MitmDesk.exe** 放在任意本地文件夹，双击启动。无需安装启动器，也无需另存 DLL 或默认配置文件。
3. 每次启动默认使用代理端口 **8080**，按 **Enter** 或点 **启动抓包** 即可。可手动输入其他端口，仅对本次运行生效。端口被占用时会提示，不会自动切换。
4. 如果没有自动找到 mitmweb，请选择原来的 `mitmweb.exe`。程序会记住路径。
5. 模拟器 Wi-Fi 的手动代理填电脑 IP 和端口 **8080**。如本次手动改过端口，请与窗口标题中的端口保持一致。程序不会修改模拟器或 Windows 的代理设置。

管理页仅监听 `127.0.0.1`，默认用 **8081**，冲突时自动换端口。模拟器请勿使用管理端口。选定的代理端口通过 `--listen-port` 覆盖 `config.yaml` 的 `listen_port`。若在 `mode` 中显式指定了 `@端口`，该模式优先使用自己的端口。

> **调试配置**
>
> 默认沿用 `--ssl-insecure`，会跳过上游服务器 TLS 证书校验。请仅在受控测试环境使用。如需恢复校验，可将[可选配置模板](src/MitmDesk.exe.config)保存到 EXE 旁，命名为 `MitmDesk.exe.config`，将 `sslInsecure` 设为 `false` 后重启。旧版同名配置的自定义项也会继续生效。

## 最常用的脚本场景 · 服务隔离

给接口请求加上 `x-router-isolate` 请求头，值填自己的工号。在已配置这条路由规则的环境里，网关会将请求转发到该工号对应的服务实例，实现接口隔离。

1. 在启动页、抓包窗口或脚本管理中打开 **使用指南与示例**，默认显示 **服务隔离**。
2. 填写 **我的工号**，预览会同步更新。建议在 **测试域名** 中填要调试的域名或 IPv4，例如 `api.example.test`。只匹配这一个主机，不填时所有经过代理的 HTTP 请求都会带上工号。
3. 点击 **保存并添加**，选好文件位置。默认文件名为 `service_isolation.py`，脚本管理会自动勾选它。启动前点 **保存选择**，抓包中可点 **保存并重启** 或 **下次启动生效**。
4. 发一条新的接口请求，在抓包页的请求头中核对 `x-router-isolate`，再通过服务日志确认请求到达目标实例。

不限定测试域名时，内置模板如下。`YOUR_ID` 会替换为你填写的工号。

```python
from mitmproxy import http
import os

def request(flow: http.HTTPFlow) -> None:
    flow.request.headers.add("x-router-isolate", "YOUR_ID")

    os.getenv("x-router-isolate")
```

`headers.add` 会追加值。如果已有脚本设置同名头，请避免同时启用。最后一行 `os.getenv` 只读取环境变量，不影响请求头。生成的脚本含有工号，请保存在本机，分享时先移除工号。

## 常用操作

| 操作 | 效果 |
| --- | --- |
| 启动设置页 → **脚本管理** | 在启动前添加脚本、勾选和排序，点击“保存选择”后回到端口设置 |
| 抓包窗口顶部 → **脚本管理** | 调整列表，选择重启或下次启动生效 |
| **使用指南与示例** | 填写工号生成服务隔离脚本，或查看修改请求头和 Mock 示例 |
| 按住 Ctrl 双击程序 | 确认端口后打开脚本管理 |
| Ctrl + Shift + S，或右键单击标题栏选择“脚本管理” | 添加、勾选和排序脚本 |
| 按住 Shift 双击程序 | 重新选择 mitmweb.exe |
| 最小化 | 窗口保留在任务栏，代理继续运行 |
| 点击 **×** 或按 **Alt + F4** | 主窗口收起到系统托盘，抓包和 Mock 继续运行 |
| 双击托盘图标、右键托盘图标选择“显示主窗口”，或再次打开程序 | 恢复主窗口 |
| 右键托盘图标或主窗口标题栏，选择 **“退出 MitmDesk”** | 停止本次启动的代理，退出前请保存所需的抓包记录 |

恢复窗口或在脚本管理中“保存并重启”都会沿用当前代理端口。要换端口，请先选择“退出 MitmDesk”，再重新打开程序。

每次启动后首次收起窗口时，MitmDesk 会发送一条 Windows 通知，系统设置可能会将它静音。后台代理异常退出时，程序也会提示。

### 加载 Mock 或请求修改脚本

启动设置页和抓包窗口顶部都有 **脚本管理** 和 **使用指南与示例**。窗口收起后，也可以右键单击托盘图标进入脚本管理。

如需其他脚本，打开指南，选择“修改请求头”或“Mock 接口响应”，点击“另存为 .py”。把示例中的 `api.example.test` 和路径改成自己的测试接口。仅导出新文件不会启用脚本。如果覆盖的是已加载的脚本，mitmweb 会自动重载。

在“脚本管理”中点“添加脚本”，也可把可信的 `.py` 文件拖进列表。勾选后，启动设置页会显示已选数量，抓包时顶部显示本次传入的脚本数量。启动器会记住路径和顺序，每个勾选项对应一个 `-s` 参数。例如选择两个文件后，实际启动命令相当于下面这一行。

```bat
mitmweb --ssl-insecure --no-web-open-browser --web-host 127.0.0.1 --listen-port 8080 --web-port 8081 -s "D:\Mock Scripts\a.py" -s "D:\Mock Scripts\b.py"
```

- **修改脚本内容**时，保存文件后由 mitmweb 自动重载。可以发送一条新请求验证。
- **调整脚本列表**时，可选“下次启动生效”或“保存并重启”。重启会清空未保存的抓包记录。
- **已有配置**中如果设置了 `scripts`，mitmweb 12.3.2 会优先使用本次命令行传入的脚本列表。取消所有勾选并重启即可恢复原配置。

## 单文件版在本机保存什么

- 两个 WebView2 托管组件直接从 EXE 加载。原生加载器和第三方许可自动缓存到 `%LOCALAPPDATA%\MitmDesk\runtime` 下，缺失或损坏时程序会从内嵌资源恢复。
- 脚本列表、窗口位置、mitmweb 路径和 WebView2 数据继续保存在 `%LOCALAPPDATA%\MitmDesk`。移动 EXE 不会移动这些设置，也不会打包个人脚本。
- 如果旧版配置里自定义过工作目录或 TLS 校验选项，请保留原配置文件。只用默认设置时可单独复制 EXE。

## 本地构建和测试

在 Windows 上运行 [src/build-local.cmd](src/build-local.cmd)。它使用 .NET Framework 4.8 的 C# 编译器和仓库中的 WebView2 组件，在仓库根目录生成独立的 `MitmDesk-local.exe`，保留原有程序。构建所用的 DLL 和默认配置在 [src](src) 目录。

[src/tests](src/tests) 包含 C# 检查和使用本机回环地址的 Python 集成测试。已在 Linux 下对 mitmweb 12.3.2 验证登录、实时抓包、服务隔离模板的请求头和域名匹配、Mock、脚本加载顺序、请求头修改、热重载、默认端口 8080、端口冲突后手动选择其他端口和退出后释放端口。Windows 端口选择窗口、系统托盘、通知、隐藏控制台和退出时的进程回收仍需真机验证。

[单文件检查](src/tests/PortableChecks.cs) 会将 EXE 单独复制到临时目录，验证托管组件解析、默认设置、原生文件内容、缓存复用以及缺失和损坏修复。可在仓库根目录的 Windows 命令提示符中运行。

```bat
"%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /platform:x64 /out:PortableChecks.exe src\tests\PortableChecks.cs
PortableChecks.exe MitmDesk.exe
```

服务隔离模板可用本机回环地址验证。构建 [Checks.cs](src/tests/Checks.cs) 时一并编译 src 下的 SessionInfo、NativeSession、ScriptSet、LaunchSettings 和 IsolationScript。运行 `Checks.exe --export-isolation <新目录>` 可生成三份使用测试工号的脚本。在 Linux 上按 [smoke_scripts.py](src/tests/smoke_scripts.py) 顶部的说明传入该目录，即可验证请求头追加和域名匹配。

WebView2 组件的许可与第三方声明见 [LICENSE](docs/LICENSE.txt) 和 [NOTICE](docs/NOTICE.txt)。
