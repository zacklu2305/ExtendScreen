# ExtendScreen
Present only one chosen window on a second monitor (projector or TV) while your laptop screen stays private.
Developed by Zack Lu

## Get .NET 8 SDK (no admin rights needed)
`curl.exe -sSL https://builds.dotnet.microsoft.com/dotnet/Sdk/8.0.428/dotnet-sdk-8.0.428-win-x64.zip -o dotnet8.zip && mkdir %LOCALAPPDATA%\Microsoft\dotnet && tar.exe -xf dotnet8.zip -C %LOCALAPPDATA%\Microsoft\dotnet`

## Build
`%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe build ExtendScreen.csproj`

## Publish portable single-file .exe
`%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe publish ExtendScreen.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false -o "%USERPROFILE%\Desktop\ExtendScreen-Portable"`
