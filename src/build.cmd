@echo off
rem Build SQLBackupRestore.exe and SQLBackupRestore-Setup.exe with the C# compiler included in .NET Framework 4.8 (no SDK needed)
setlocal
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
set REFS=/r:System.dll /r:System.Core.dll /r:System.Data.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Security.dll /r:System.Web.Extensions.dll /r:"%FW%\System.IO.Compression.dll" /r:"%FW%\System.IO.Compression.FileSystem.dll" /r:Microsoft.CSharp.dll /r:lib\webview2\Microsoft.Web.WebView2.Core.dll /r:lib\webview2\Microsoft.Web.WebView2.WinForms.dll
set UIRES=/resource:ui\index.html,ui.index.html /resource:ui\app.css,ui.app.css /resource:ui\app.js,ui.app.js /resource:ui\fonts\Geist-Variable.woff2,ui.fonts.Geist-Variable.woff2 /resource:ui\fonts\GeistMono-Variable.woff2,ui.fonts.GeistMono-Variable.woff2 /resource:lib\webview2\Microsoft.Web.WebView2.Core.dll,lib.Microsoft.Web.WebView2.Core.dll /resource:lib\webview2\Microsoft.Web.WebView2.WinForms.dll,lib.Microsoft.Web.WebView2.WinForms.dll /resource:lib\webview2\x64\WebView2Loader.dll,lib.x64.WebView2Loader.dll /resource:lib\webview2\x86\WebView2Loader.dll,lib.x86.WebView2Loader.dll
set SRC=Core.cs Services.cs Engine.cs Remote.cs BotUi.cs WebPage.cs Theme.cs Dialogs.cs Windows2.cs MainForm.cs Program.cs Updater.cs UpdateUi.cs Progress.cs WebUi.cs MainForm.Web.cs MainForm.Dialogs.cs
if not exist _build mkdir _build
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /out:_build\stage1.exe %REFS% %UIRES% /win32manifest:app.manifest %SRC% || exit /b 1
_build\stage1.exe --make-icon _build\app.ico || exit /b 1
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /out:..\SQLBackupRestore.exe %REFS% %UIRES% /win32manifest:app.manifest /win32icon:_build\app.ico %SRC% || exit /b 1
copy /y app.config ..\SQLBackupRestore.exe.config >nul
echo OK ..\SQLBackupRestore.exe
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /out:..\SQLBackupRestore-Setup.exe %REFS% /win32manifest:app.manifest /win32icon:_build\app.ico /resource:..\SQLBackupRestore.exe,app.exe /resource:app.config,app.config /resource:..\MULAI-DI-SINI.txt,readme.txt Core.cs Theme.cs setup\Setup.cs || exit /b 1
echo OK ..\SQLBackupRestore-Setup.exe
