@echo off
setlocal
pushd "%~dp0.."
set "COMPILER=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%COMPILER%" (
  echo .NET Framework 4.8 C# compiler is required.
  popd
  exit /b 1
)
"%COMPILER%" /nologo /codepage:65001 /noconfig /target:winexe /platform:x64 /optimize+ /win32manifest:src\desktop.manifest /win32icon:src\mitmdesk.ico /out:MitmDesk-local.exe /r:System.dll /r:System.Core.dll /r:System.Configuration.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Xml.dll /r:lib\Microsoft.Web.WebView2.Core.dll /r:lib\Microsoft.Web.WebView2.WinForms.dll src\Desktop.cs src\SessionInfo.cs src\NativeSession.cs src\ScriptSet.cs src\ScriptDialog.cs src\LaunchSettings.cs src\PortDialog.cs src\ScriptGuide.cs src\AdbClient.cs src\EmulatorProxy.cs src\EmulatorDialog.cs
if errorlevel 1 (
  popd
  exit /b 1
)
copy /y MitmDesk.exe.config MitmDesk-local.exe.config >nul
echo Built MitmDesk-local.exe
popd
