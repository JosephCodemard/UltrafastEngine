@echo off
rem install.bat - install the UltrafastEngine program and plugins from a release (Windows x64 and arm64). Same syntax and record as install.sh.
rem
rem Downloads components.tsv and SHA256SUMS, picks the archives for this computer (cli and one plugins.ID archive per plugin), checks every
rem SHA-256 with certutil (a mismatch stops before anything is installed), refuses archives with absolute paths, .., links or ZOS-API
rem files (Ansys property, never installed) and unpacks them with tar.exe (Windows 10 1803 or newer) into the prefix.
rem No Python and no .NET needed. Written files are listed in PREFIX\.ultrafast-install.txt for --uninstall.
rem Layout: PREFIX\bin\ultrafast.exe and PREFIX\bin\plugins\ID (the folder the program searches). Default prefix: %LOCALAPPDATA%\UltrafastEngine.
rem Test hook: UF_ARCH (X64 or ARM64). Exit codes: 0 done, 1 error, 2 wrong usage.
setlocal EnableExtensions EnableDelayedExpansion

set "REPO_URL=https://github.com/JosephCodemard/UltrafastEngine"
set "RECORD_NAME=.ultrafast-install.txt"
set "TAB=	"
set "PLUGINS="
set "MODE="
set "ALL=0"
set "LIST=0"
set "UNINSTALL=0"
set "NO_PATH=0"
set "YES=0"
set "HELP=0"
set "VERSION=latest"
set "PREFIX=%LOCALAPPDATA%\UltrafastEngine"
set "BASE="
set "PLATFORM="
set "TMPD="
rem the tar, curl and sort of Windows (a GNU tar on the PATH reads C: as a remote host, a GNU sort does not know /r)
set "TAR=tar.exe"
set "CURL=curl.exe"
set "SORT=sort.exe"
if exist "%SystemRoot%\System32\tar.exe" set "TAR=%SystemRoot%\System32\tar.exe"
if exist "%SystemRoot%\System32\curl.exe" set "CURL=%SystemRoot%\System32\curl.exe"
if exist "%SystemRoot%\System32\sort.exe" set "SORT=%SystemRoot%\System32\sort.exe"

:parse
if "%~1"=="" goto parsed
set "A=%~1"
set "C=!A:~0,1!"
if "!C!"=="-" set "MODE="
if /i "!A!"=="--plugins" set "MODE=plugins" & shift & goto parse
if /i "!A!"=="--all" set "ALL=1" & shift & goto parse
if /i "!A!"=="--none" shift & goto parse
if /i "!A!"=="--list" set "LIST=1" & shift & goto parse
if /i "!A!"=="--uninstall" set "UNINSTALL=1" & shift & goto parse
if /i "!A!"=="--no-path" set "NO_PATH=1" & shift & goto parse
if /i "!A!"=="-y" set "YES=1" & shift & goto parse
if /i "!A!"=="--yes" set "YES=1" & shift & goto parse
if /i "!A!"=="--help" set "HELP=1" & shift & goto parse
if /i "!A!"=="-h" set "HELP=1" & shift & goto parse
if /i "!A!"=="--version" if "%~2"=="" goto usage_value
if /i "!A!"=="--version" set "VERSION=%~2" & shift & shift & goto parse
if /i "!A!"=="--prefix" if "%~2"=="" goto usage_value
if /i "!A!"=="--prefix" set "PREFIX=%~2" & shift & shift & goto parse
if /i "!A!"=="--base-url" if "%~2"=="" goto usage_value
if /i "!A!"=="--base-url" set "BASE=%~2" & shift & shift & goto parse
if /i "!A!"=="--platform" if "%~2"=="" goto usage_value
if /i "!A!"=="--platform" set "PLATFORM=%~2" & shift & shift & goto parse
if "!MODE!"=="plugins" if not "!C!"=="-" set "PLUGINS=!PLUGINS! !A!" & shift & goto parse
echo install.bat: unknown option: !A!
echo Try: install.bat --help
exit /b 2

:usage_value
echo install.bat: %~1 needs a value
exit /b 2

:parsed
if "!HELP!"=="1" goto usage
if /i "!VERSION:~0,1!"=="v" set "VERSION=!VERSION:~1!"
for %%I in ("!PREFIX!") do set "PREFIX=%%~fI"
if "!PREFIX:~-1!"=="\" set "PREFIX=!PREFIX:~0,-1!"
set "RECORD=!PREFIX!\!RECORD_NAME!"

if not defined PLATFORM call :detect_platform
if not defined PLATFORM goto fail
if not "!PLATFORM!"=="win-x64" if not "!PLATFORM!"=="win-arm64" call :die "unsupported platform !PLATFORM! (win-x64, win-arm64)" & goto fail

if not defined BASE (
  if /i "!VERSION!"=="latest" (set "BASE=!REPO_URL!/releases/latest/download") else set "BASE=!REPO_URL!/releases/download/v!VERSION!"
)
set "BASE_KIND=dir"
if not "!BASE:://=!"=="!BASE!" set "BASE_KIND=url"
if /i "!BASE:~0,7!"=="file://" set "BASE_KIND=dir" & set "BASE=!BASE:~7!"
if "!BASE:~0,1!!BASE:~2,1!"=="/:" set "BASE=!BASE:~1!"
if "!BASE_KIND!"=="dir" for %%I in ("!BASE!") do set "BASE=%%~fI"

if "!UNINSTALL!"=="1" goto uninstall

set "TMPD=%TEMP%\uf-install-%RANDOM%%RANDOM%"
mkdir "!TMPD!" || (call :die "cannot create a temporary folder" & goto fail)
set "TSV=!TMPD!\components.tsv"
set "SUMS=!TMPD!\SHA256SUMS"
call :fetch components.tsv "!TSV!" || goto fail
call :fetch SHA256SUMS "!SUMS!" || goto fail
set "REL_VERSION="
for /f "tokens=3" %%V in ('findstr /b /c:"# ultrafast " "!TSV!"') do set "REL_VERSION=%%V"
if not defined REL_VERSION call :die "components.tsv has no header line: # ultrafast VERSION" & goto fail
rem the files of a pre-release carry its base version: --version 1.0.0a4 (tag v1.0.0a4) installs a release folder that holds 1.0.0
set "VERSION_OK=0"
if /i "!VERSION!"=="latest" set "VERSION_OK=1"
if "!VERSION!"=="!REL_VERSION!" set "VERSION_OK=1"
if "!VERSION_OK!"=="0" call :prerelease_of "!VERSION!" "!REL_VERSION!"
if "!VERSION_OK!"=="0" call :die "this release holds version !REL_VERSION!, not !VERSION!" & goto fail

set "KNOWN="
for /f "usebackq tokens=1,2 delims=%TAB%" %%a in ("!TSV!") do call :collect "%%a" "%%b"
if "!LIST!"=="1" goto list

rem ---- which plugins
set "WANT="
if "!ALL!"=="1" set "WANT=!KNOWN!"
for %%p in (!PLUGINS!) do (
  if /i not "%%p"=="none" (
    call :alias "%%p"
    set "OK=0"
    for %%k in (!KNOWN!) do if "%%k"=="!ALIASED!" set "OK=1"
    if "!OK!"=="0" (
      call :die "unknown plugin %%p, known:!KNOWN!"
      goto fail
    )
    set "WANT=!WANT! !ALIASED!"
  )
)
set "PLAN="
for %%p in (!WANT!) do (
  call :pick "plugins.%%p"
  if not defined ROW_FILE (
    call :die "plugin %%p is not built for !PLATFORM!"
    goto fail
  )
  set "RQ=!ROW_REQ:,= !"
  for %%r in (!RQ!) do (
    set "R=%%r"
    if "!R:~0,8!"=="plugins." call :addplan "!R:~8!"
  )
  call :addplan "%%p"
)
set "COMPONENTS=cli"
for %%p in (!PLAN!) do set "COMPONENTS=!COMPONENTS! plugins.%%p"

rem ---- 1. download, verify, check, unpack (everything before the first write to the prefix)
set "STAGE=!TMPD!\stage"
mkdir "!STAGE!"
for %%c in (!COMPONENTS!) do (
  call :stage "%%c" || goto fail
)

rem ---- 2. install: drop the old files of these components, copy the new ones, record them
if not exist "!PREFIX!" mkdir "!PREFIX!"
set "NEWREC=!TMPD!\record.new"
> "!NEWREC!" echo # ultrafast-install 1 !REL_VERSION! !PLATFORM!
if exist "!RECORD!" for /f "usebackq tokens=1-3 delims=%TAB%" %%a in ("!RECORD!") do call :carry "%%a" "%%b" "%%c"
for %%c in (!COMPONENTS!) do call :place "%%c"
if not exist "!PREFIX!\bin\ultrafast.exe" if not exist "!PREFIX!\bin\ultrafast.cmd" call :die "the cli archive holds no bin\ultrafast.exe" & goto fail

rem ---- 3. PATH (user level)
set "ONPATH=no"
if "!NO_PATH!"=="0" (
  set "UF_BIN=!PREFIX!\bin"
  powershell -NoProfile -Command "$b=$env:UF_BIN; $p=[Environment]::GetEnvironmentVariable('Path','User'); if(-not $p){$p=''}; if(($p -split ';') -notcontains $b){[Environment]::SetEnvironmentVariable('Path',(($p.TrimEnd(';')+';'+$b).TrimStart(';')),'User')}" >nul 2>&1 && set "ONPATH=yes"
)
if "!ONPATH!"=="yes" >>"!NEWREC!" echo path%TAB%!PREFIX!\bin%TAB%-
copy /y "!NEWREC!" "!RECORD!" >nul

echo.
echo Installed UltrafastEngine !REL_VERSION! for !PLATFORM! in !PREFIX!
echo   program : !PREFIX!\bin\ultrafast.exe
if defined PLAN (echo   plugins :!PLAN! in !PREFIX!\bin\plugins) else echo   plugins : none, add them with: install.bat --plugins ID ...
if "!ONPATH!"=="yes" (echo   path    : !PREFIX!\bin was added to your user PATH, open a new terminal) else echo   note    : run !PREFIX!\bin\ultrafast.exe, or add !PREFIX!\bin to your PATH
echo Uninstall: install.bat --uninstall --prefix "!PREFIX!"
call :cleanup
exit /b 0

rem ------------------------------------------------------------------------------------------------ --list
:list
echo UltrafastEngine !REL_VERSION!, plugins for !PLATFORM!, prefix !PREFIX!
echo plugin      size  installed  description
for %%p in (!KNOWN!) do (
  call :pick "plugins.%%p"
  set "INST=-"
  if exist "!RECORD!" findstr /b /c:"plugins.%%p%TAB%" "!RECORD!" >nul && set "INST=[installed]"
  set /a KB=!ROW_SIZE!/1000
  echo %%p  !KB! kB  !INST!  !ROW_DESC!
)
call :cleanup
exit /b 0

rem ------------------------------------------------------------------------------------------------ --uninstall
:uninstall
if not exist "!RECORD!" call :die "nothing to remove: !RECORD! does not exist" & goto fail
set "TMPD=%TEMP%\uf-install-%RANDOM%%RANDOM%"
mkdir "!TMPD!"
set "NEWREC=!TMPD!\record.new"
set "FILTER="
for %%p in (!PLUGINS!) do (
  call :alias "%%p"
  set "FILTER=!FILTER! plugins.!ALIASED!"
)
if defined FILTER set "FILTER=!FILTER! "
set "REMOVED=0"
set "KEPT=0"
for /f "usebackq delims=" %%h in (`findstr /b "#" "!RECORD!"`) do > "!NEWREC!" echo %%h
for /f "usebackq tokens=1-3 delims=%TAB%" %%a in ("!RECORD!") do call :unrec "%%a" "%%b" "%%c"
for /f "delims=" %%d in ('dir /ad /b /s "!PREFIX!" 2^>nul ^| "!SORT!" /r') do rd "%%d" 2>nul
findstr /v /b "#" "!NEWREC!" >nul 2>&1
if errorlevel 1 (
  del /q "!RECORD!"
  rd "!PREFIX!" 2>nul
) else (
  copy /y "!NEWREC!" "!RECORD!" >nul
)
echo Removed !REMOVED! file^(s^) from !PREFIX!, !KEPT! kept.
echo pip packages are not touched, remove them with: pip uninstall ultrafast-engine
call :cleanup
exit /b 0

:unrec
set "UC=%~1"
if "!UC:~0,1!"=="#" exit /b 0
if defined FILTER if "!FILTER: %~1 =!"=="!FILTER!" >>"!NEWREC!" echo %~1%TAB%%~2%TAB%%~3& exit /b 0
if "%~1"=="path" (
  set "UF_BIN=%~2"
  powershell -NoProfile -Command "$b=$env:UF_BIN; $p=[Environment]::GetEnvironmentVariable('Path','User'); if($p){[Environment]::SetEnvironmentVariable('Path',((($p -split ';') | Where-Object { $_ -and $_ -ne $b }) -join ';'),'User')}" >nul 2>&1
  exit /b 0
)
set "R=%~2"
set "R=!R:/=\!"
if "!R:~0,1!"=="\" exit /b 0
if not "!R:..=!"=="!R!" exit /b 0
if not "!R::=!"=="!R!" exit /b 0
if not exist "!PREFIX!\!R!" exit /b 0
if "!YES!"=="0" (
  call :sha256 "!PREFIX!\!R!" CUR
  if /i not "!CUR!"=="%~3" (
    echo kept !R!, changed since installation, -y removes it
    set /a KEPT+=1
    >>"!NEWREC!" echo %~1%TAB%%~2%TAB%%~3
    exit /b 0
  )
)
del /f /q "!PREFIX!\!R!"
set /a REMOVED+=1
exit /b 0

rem ------------------------------------------------------------------------------------------------ subroutines
:usage
echo Install the UltrafastEngine program and plugins from a release. No Python needed.
echo.
echo   install.bat [--plugins ID ...] [--all] [--list] [--version X] [--prefix DIR]
echo               [--base-url URL or DIR] [--platform win-x64 or win-arm64] [--no-path] [-y]
echo   install.bat --uninstall [--plugins ID ...] [--prefix DIR] [-y]
echo.
echo   --plugins ID ...    plugins to install, for example hitran coatings fitting gpu ao twin zemax, twin adds fitting
echo   --all               every plugin built for this platform
echo   --list              show the plugins of the release and which are installed, then stop
echo   --version X         a release version such as 1.0.0, default latest
echo   --prefix DIR        install here, default %%LOCALAPPDATA%%\UltrafastEngine
echo   --base-url URL/DIR  where components.tsv, SHA256SUMS and the archives are, a web address or a folder for offline use
echo   --uninstall         remove what this script installed, only the plugins named if --plugins is given
echo   --no-path           do not add PREFIX\bin to your user PATH
echo   -y                  remove changed files too when uninstalling
echo.
echo Example: install.bat --plugins coatings hitran
exit /b 0

:die
echo install.bat: error: %~1
exit /b 1

:fail
call :cleanup
exit /b 1

:prerelease_of
rem :prerelease_of VERSION BASE  sets VERSION_OK=1 when VERSION is BASE followed by aN, bN or rcN (N digits only)
set "PR_V=%~1"
set "PR_B=%~2"
set "PR_REST="
call set "PR_REST=%%PR_V:*%PR_B%=%%"
if not "!PR_B!!PR_REST!"=="!PR_V!" exit /b 0
if "!PR_REST!"=="" exit /b 0
echo %PR_REST%| findstr /r /x /c:"a[0-9][0-9]*" /c:"b[0-9][0-9]*" /c:"rc[0-9][0-9]*" >nul && set "VERSION_OK=1"
exit /b 0

:cleanup
if defined TMPD if exist "!TMPD!" rd /s /q "!TMPD!" 2>nul
exit /b 0

:detect_platform
set "ARCH=%UF_ARCH%"
if not defined ARCH for /f "delims=" %%A in ('powershell -NoProfile -Command "[System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()" 2^>nul') do set "ARCH=%%A"
if not defined ARCH if defined PROCESSOR_ARCHITEW6432 set "ARCH=%PROCESSOR_ARCHITEW6432%"
if not defined ARCH set "ARCH=%PROCESSOR_ARCHITECTURE%"
if /i "!ARCH!"=="X64" set "PLATFORM=win-x64"
if /i "!ARCH!"=="AMD64" set "PLATFORM=win-x64"
if /i "!ARCH!"=="Arm64" set "PLATFORM=win-arm64"
if not defined PLATFORM call :die "unsupported processor !ARCH! (x64 and arm64 are supported)"
exit /b 0

:sha256
rem :sha256 FILE VARIABLE (lower or upper case hex, no spaces)
set "%~2="
for /f "usebackq delims=" %%H in (`certutil -hashfile "%~1" SHA256 ^| findstr /r /x /c:"[0-9a-fA-F ][0-9a-fA-F ]*"`) do set "%~2=%%H"
set "%~2=!%~2: =!"
exit /b 0

:fetch
rem :fetch NAME DEST  (a folder or a web address)
if "!BASE_KIND!"=="url" goto fetch_url
if not exist "!BASE!\%~1" call :die "%~1 not found in !BASE!, is --base-url a release folder" & exit /b 1
copy /y "!BASE!\%~1" "%~2" >nul || (call :die "cannot copy %~1" & exit /b 1)
exit /b 0
:fetch_url
"!CURL!" -fL --retry 3 -sS -o "%~2" "!BASE!/%~1" || (call :die "download failed: !BASE!/%~1" & exit /b 1)
exit /b 0

:collect
rem :collect NAME PLATFORM  adds the plugin id to KNOWN when the row is for this platform or any
set "N=%~1"
if not "!N:~0,8!"=="plugins." exit /b 0
if /i not "%~2"=="!PLATFORM!" if /i not "%~2"=="any" exit /b 0
set "N=!N:~8!"
for %%k in (!KNOWN!) do if "%%k"=="!N!" exit /b 0
set "KNOWN=!KNOWN! !N!"
exit /b 0

:alias
set "ALIASED=%~1"
for %%a in (transform transforms fit) do if /i "%~1"=="%%a" set "ALIASED=fitting"
for %%a in (digital-twin mcp) do if /i "%~1"=="%%a" set "ALIASED=twin"
for %%a in (adaptive-optics slm dm) do if /i "%~1"=="%%a" set "ALIASED=ao"
for %%a in (cuda opencl metal) do if /i "%~1"=="%%a" set "ALIASED=gpu"
for %%a in (hapi gas water) do if /i "%~1"=="%%a" set "ALIASED=hitran"
for %%a in (coating thin-film multilayer) do if /i "%~1"=="%%a" set "ALIASED=coatings"
if /i "%~1"=="opticstudio" set "ALIASED=zemax"
exit /b 0

:addplan
for %%k in (!PLAN!) do if "%%k"=="%~1" exit /b 0
set "PLAN=!PLAN! %~1"
exit /b 0

:pick
rem :pick NAME  sets ROW_FILE ROW_SHA ROW_SIZE ROW_REQ ROW_DESC from components.tsv (this platform first, else any)
set "ROW_FILE="
set "ROW_EXACT=0"
for /f "usebackq tokens=1-7 delims=%TAB%" %%a in ("!TSV!") do (
  if "%%a"=="%~1" (
    if /i "%%b"=="!PLATFORM!" (
      set "ROW_FILE=%%c" & set "ROW_SHA=%%d" & set "ROW_SIZE=%%e" & set "ROW_REQ=%%f" & set "ROW_DESC=%%g" & set "ROW_EXACT=1"
    ) else if /i "%%b"=="any" if "!ROW_EXACT!"=="0" (
      set "ROW_FILE=%%c" & set "ROW_SHA=%%d" & set "ROW_SIZE=%%e" & set "ROW_REQ=%%f" & set "ROW_DESC=%%g"
    )
  )
)
exit /b 0

:stage
rem :stage COMPONENT  download, SHA-256 against components.tsv and SHA256SUMS, safety check, unpack into the staging folder
call :pick "%~1"
if not defined ROW_FILE call :die "%~1 is not in this release for !PLATFORM!" & exit /b 1
set "FILE=!ROW_FILE!"
set "LISTED="
for /f "usebackq tokens=1,2" %%a in ("!SUMS!") do if "%%b"=="!FILE!" set "LISTED=%%a"
if not defined LISTED call :die "!FILE! is not listed in SHA256SUMS" & exit /b 1
if /i not "!LISTED!"=="!ROW_SHA!" call :die "SHA256SUMS and components.tsv disagree about !FILE!" & exit /b 1
echo downloading !FILE!
call :fetch "!FILE!" "!TMPD!\!FILE!" || exit /b 1
call :sha256 "!TMPD!\!FILE!" GOT
if /i not "!GOT!"=="!ROW_SHA!" (
  del /q "!TMPD!\!FILE!"
  call :die "SHA-256 mismatch for !FILE!, expected !ROW_SHA! got !GOT!, nothing was installed"
  exit /b 1
)
"!TAR!" -tf "!TMPD!\!FILE!" > "!TMPD!\members.txt" || (call :die "!FILE! is not a readable archive" & exit /b 1)
rem PowerShell, not findstr: findstr mangles backslashes in its patterns. Any other exit code than 0 or 3 refuses the archive.
set "UF_LIST=!TMPD!\members.txt"
powershell -NoProfile -Command "$n=Get-Content -LiteralPath $env:UF_LIST; if($n -match '(^|[/\\])zosapi[^/\\]*$'){exit 3}; if($n -match '^[/\\]|(^|[/\\])\.\.([/\\]|$)|:'){exit 4}; exit 0"
set "CHK=!ERRORLEVEL!"
if "!CHK!"=="3" call :die "!FILE! holds a ZOS-API file, refused because it is Ansys property" & exit /b 1
if not "!CHK!"=="0" call :die "!FILE! holds an absolute or parent path, refused" & exit /b 1
mkdir "!STAGE!\%~1"
"!TAR!" -xf "!TMPD!\!FILE!" -C "!STAGE!\%~1" || (call :die "cannot unpack !FILE!" & exit /b 1)
set "LNK="
for /f "delims=" %%l in ('dir /a:l /s /b "!STAGE!\%~1" 2^>nul') do set "LNK=%%l"
if defined LNK call :die "!FILE! holds a link, refused" & exit /b 1
exit /b 0

:carry
rem :carry COMP REL SHA  old record line: remove its file when the component is reinstalled, else keep the line
set "KC=%~1"
if "!KC:~0,1!"=="#" exit /b 0
if "%~1"=="path" exit /b 0
for %%c in (!COMPONENTS!) do if "%%c"=="%~1" (
  set "KR=%~2"
  set "KR=!KR:/=\!"
  if not "!KR:..=!"=="!KR!" exit /b 0
  if exist "!PREFIX!\!KR!" del /f /q "!PREFIX!\!KR!"
  exit /b 0
)
>>"!NEWREC!" echo %~1%TAB%%~2%TAB%%~3
exit /b 0

:place
rem :place COMPONENT  copy the staged files into the prefix and record them
set "SRC=!STAGE!\%~1"
rem the root of FOR /R cannot be a delayed-expansion variable, so it is written with percent expansion
for /r "%STAGE%\%~1" %%f in (*) do (
  set "FULL=%%f"
  set "REL=!FULL:%SRC%\=!"
  for %%d in ("!PREFIX!\!REL!") do if not exist "%%~dpd" mkdir "%%~dpd"
  copy /y "%%f" "!PREFIX!\!REL!" >nul
  call :sha256 "!PREFIX!\!REL!" HASH
  set "RELS=!REL:\=/!"
  >>"!NEWREC!" echo %~1%TAB%!RELS!%TAB%!HASH!
)
exit /b 0
