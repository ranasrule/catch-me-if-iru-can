@echo off
setlocal
cd /d "%~dp0"
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
taskkill /IM Iru.exe /F >nul 2>&1
"%CSC%" -nologo -target:winexe -optimize+ -codepage:65001 -win32icon:cat.ico -out:Iru.exe ^
 -r:System.Windows.Forms.dll -r:System.Drawing.dll -r:System.Web.Extensions.dll ^
 Program.cs ^
 -resource:sprites\cat_belly.png,cat_belly.png ^
 -resource:sprites\cat_belly2.png,cat_belly2.png ^
 -resource:sprites\cat_belly3.png,cat_belly3.png ^
 -resource:sprites\cat_belly4.png,cat_belly4.png ^
 -resource:sprites\cat_crouch.png,cat_crouch.png ^
 -resource:sprites\cat_crouch2.png,cat_crouch2.png ^
 -resource:sprites\cat_crouch3.png,cat_crouch3.png ^
 -resource:sprites\cat_crouch4.png,cat_crouch4.png ^
 -resource:sprites\cat_groom.png,cat_groom.png ^
 -resource:sprites\cat_groom2.png,cat_groom2.png ^
 -resource:sprites\cat_groom3.png,cat_groom3.png ^
 -resource:sprites\cat_groom4.png,cat_groom4.png ^
 -resource:sprites\cat_run.png,cat_run.png ^
 -resource:sprites\cat_run2.png,cat_run2.png ^
 -resource:sprites\cat_run3.png,cat_run3.png ^
 -resource:sprites\cat_run4.png,cat_run4.png ^
 -resource:sprites\cat_scratch.png,cat_scratch.png ^
 -resource:sprites\cat_scratch2.png,cat_scratch2.png ^
 -resource:sprites\cat_scratch3.png,cat_scratch3.png ^
 -resource:sprites\cat_scratch4.png,cat_scratch4.png ^
 -resource:sprites\cat_sit.png,cat_sit.png ^
 -resource:sprites\cat_sleep.png,cat_sleep.png ^
 -resource:sprites\cat_sniff.png,cat_sniff.png ^
 -resource:sprites\cat_sniff2.png,cat_sniff2.png ^
 -resource:sprites\cat_sniff3.png,cat_sniff3.png ^
 -resource:sprites\cat_sniff4.png,cat_sniff4.png ^
 -resource:sprites\cat_stretch.png,cat_stretch.png ^
 -resource:sprites\cat_stretch2.png,cat_stretch2.png ^
 -resource:sprites\cat_stretch3.png,cat_stretch3.png ^
 -resource:sprites\cat_stretch4.png,cat_stretch4.png ^
 -resource:sprites\cat_dance.png,cat_dance.png ^
 -resource:sprites\cat_dance2.png,cat_dance2.png ^
 -resource:sprites\cat_dance3.png,cat_dance3.png ^
 -resource:sprites\cat_dance4.png,cat_dance4.png ^
 -resource:sprites\cat_dance5.png,cat_dance5.png ^
 -resource:sprites\cat_dance6.png,cat_dance6.png ^
 -resource:sprites\cat_swipe.png,cat_swipe.png ^
 -resource:sprites\cat_top.png,cat_top.png ^
 -resource:sprites\cat_top2.png,cat_top2.png ^
 -resource:sprites\cat_top3.png,cat_top3.png ^
 -resource:sprites\cat_top4.png,cat_top4.png
if errorlevel 1 (echo BUILD FAILED & exit /b 1)
echo BUILD OK  (Iru.exe is self-contained: sprites and icon embedded, no other files needed)
