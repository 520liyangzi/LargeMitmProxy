@echo off
setlocal
pushd "%~dp0.."
set "COMPILER=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%COMPILER%" (
  echo .NET Framework 4.8 C# compiler is required.
  popd
  exit /b 1
)
"%COMPILER%" /nologo /codepage:65001 /noconfig /target:winexe /platform:x64 /optimize+ ^
  /win32manifest:src\desktop.manifest /win32icon:src\mitmdesk.ico /out:MitmDesk-local.exe ^
  /r:System.dll /r:System.Core.dll /r:System.Configuration.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Xml.dll ^
  /r:src\lib\Microsoft.Web.WebView2.Core.dll /r:src\lib\Microsoft.Web.WebView2.WinForms.dll ^
  /resource:src\lib\Microsoft.Web.WebView2.Core.dll,Microsoft.Web.WebView2.Core.dll ^
  /resource:src\lib\Microsoft.Web.WebView2.WinForms.dll,Microsoft.Web.WebView2.WinForms.dll ^
  /resource:src\lib\WebView2Loader.dll,WebView2Loader.dll ^
  /resource:src\MitmDesk.exe.config,MitmDesk.exe.config ^
  /resource:docs\LICENSE.txt,LICENSE.txt /resource:docs\NOTICE.txt,NOTICE.txt ^
  src\Desktop.cs src\PortableBundle.cs src\SessionInfo.cs src\NativeSession.cs src\ScriptSet.cs ^
  src\ScriptDialog.cs src\IsolationScript.cs src\LaunchSettings.cs src\PortDialog.cs src\ScriptGuide.cs
if errorlevel 1 (
  popd
  exit /b 1
)
echo Built MitmDesk-local.exe - copy just this file.
popd
