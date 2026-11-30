# emby-oppo-spk

Make spk package for Synology NAS

## Installation

Copy DLLs from payload folder to /var/packages/EmbyServer/var/plugins

## Uninstall

Remove installed DLLs from /var/packages/EmbyServer/var/plugins

## Build

Preparation: create folder payload and copy required DDLs to it.

### Linux

``` sh 
mkdir -p payload && \
rm -rf payload/*.dll  && \
find ../ -path "*/bin/Release/*" -type f -name "Emby*.dll" -exec cp -t ./payload {} +`
```

`./build.sh`

### Windows

``` sh 

```

 generate EmbyOppoIntegration-1.0.0.spk
 package name and version provided in INFO file

## Known issues

Need to start / stop  emby process after install / uninstall