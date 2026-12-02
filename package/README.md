# emby-oppo-remote .spk packaging

Make spk package for Synology NAS.

Used only for Emby Server Synology package, not for Emby in Docker.

Package install / uninstall run under user `emby` and have acces to files in `/var/packages/EmbyServer/var/plugins`, User stored in `conf\privilege` file.

## Build

First of all build release DLLs
``` 
dotnet build ../src/Emby.Oppo/ -c Release
dotnet build ../src/Emby.IsoBluray/ -c Release
``` 

Script generate EmbyOppoIntegration-0.0.1.spk based on INFO file or version can be overriden by command line arguments

script copy released files to temporary `./payload` folder and store them in .spk file

### Linux

``` sh 
./build.sh -V 0.26.00
```

or under powershell

``` sh 
pwsh build.ps1 --Version 0.28.0
```

samples:

```
$ ./build.sh -v 0.26.0
Building EmbyOppoIntegration-0.26.0.spk with 2 DLL(s):
  - payload/Emby.IsoBluray.dll
  - payload/Emby.Oppo.dll
Built EmbyOppoIntegration-0.26.0.spk successfully.

$ ./build.sh -v 0.27.0
Building EmbyOppoIntegration-0.27.0.spk with 2 DLL(s):
  - payload/Emby.IsoBluray.dll
  - payload/Emby.Oppo.dll
Built EmbyOppoIntegration-0.27.0.spk successfully.

$ pwsh build.ps1 --Version 0.28.0
Building EmbyOppoIntegration-0.28.0.spk with 2 DLL(s):
  - payload/Emby.IsoBluray.dll
  - payload/Emby.Oppo.dll
Built EmbyOppoIntegration-0.28.0.spk successfully.

$ pwsh build.ps1 --Version 0.29.0
Building EmbyOppoIntegration-0.29.0.spk with 2 DLL(s):
  - payload/Emby.IsoBluray.dll
  - payload/Emby.Oppo.dll
Built EmbyOppoIntegration-0.29.0.spk successfully.
```

### Windows

``` sh 
powershell -ExecutionPolicy Bypass -File build.ps1 -Version 0.30.0
```

sample:

```
>powershell -ExecutionPolicy Bypass -File build.ps1 --Version 0.30.0
Building EmbyOppoIntegration-0.30.0.spk with 2 DLL(s):
  - payload\Emby.IsoBluray.dll
  - payload\Emby.Oppo.dll
Built EmbyOppoIntegration-0.30.0.spk successfully.
```
