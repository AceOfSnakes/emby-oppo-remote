# emby-oppo-spk

Make spk package for Synology NAS

## Installation

Copy DLLs from payload folder to /var/packages/EmbyServer/var/plugins

## Uninstall

Remove installed DLLs from /var/packages/EmbyServer/var/plugins

## Build

Preparation: create folder payload and copy required DDLs to it.

generate EmbyOppoIntegration-1.0.0.spk

package name and version provided in INFO file

### Linux

``` sh 
mkdir -p payload && \
rm -rf payload/*.dll  && \
find ../ -path "*/bin/Release/*" -type f -name "Emby*.dll" -exec cp -t ./payload {} +`

./build.sh
```

### Windows

``` sh 
if not exist payload mkdir payload & del /q payload\*.dll 2>nul & for /r ".." %f in (Emby*.dll) do @echo %f | findstr /i "\\bin\\Release\\" >nul && copy /y "%f" "payload\" >nul

powershell -ExecutionPolicy Bypass -File build.ps1 
```


