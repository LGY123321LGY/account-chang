@echo off
setlocal
cd /d "%~dp0"
set "FX=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
"%FX%\csc.exe" /nologo /codepage:65001 /platform:x64 /target:exe /main:ButtonCheck /optimize+ /out:WpfCheck.exe /lib:"%FX%\WPF" /r:PresentationCore.dll,PresentationFramework.dll,WindowsBase.dll,System.Xaml.dll,UIAutomationClient.dll,UIAutomationTypes.dll,System.Web.Extensions.dll,System.Security.dll,System.Windows.Forms.dll /r:"%FX%\netstandard.dll",Tomlyn.dll Core.cs Workspace.cs SharedToml.cs Sidebar.cs Continuity.cs Recovery.cs Environment.cs Switch.cs Profiles.cs Login.cs Themes.cs Shell.cs AccountsView.cs Panel.cs ButtonCheck.cs
exit /b %errorlevel%
