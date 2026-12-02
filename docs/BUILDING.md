# 雨雪と浮上のビルド手順

リポジトリのルートで以下の操作を行います。

## ソースからビルドする

[.NET SDK 11.0.100](https://dotnet.microsoft.com/en-us/download/dotnet/11.0) と [YMM4 Lite 4.58.0.0](https://manjubox.net/ymm4/release/4.58.0.0/) の参照 DLL を使います。ビルド対象は `net11.0-windows10.0.19041.0` です。ビルド時に検証済みの YMM4 DLL の SHA-256 と参照先を照合します。

PowerShell で SDK、YMM4、NuGet キャッシュのパスを環境に合わせて設定します。NuGet キャッシュには [Microsoft.Windows.SDK.NET.Ref 10.0.19041.87](https://www.nuget.org/packages/Microsoft.Windows.SDK.NET.Ref/10.0.19041.87) が必要です。既存のキャッシュを使えます。未取得の場合は、先に NuGet.org からキャッシュへ復元します。

```powershell
$buildSettings = @{
    DotNetPath = 'C:\Program Files\dotnet\dotnet.exe'
    YMM4DirPath = 'C:\Apps\YukkuriMovieMaker4L_4.58.0.0'
    WindowsSdkCache = "$env:USERPROFILE\.nuget\packages"
}
# Windows SDK の参照パッケージが未取得の場合だけ実行します。
& $buildSettings.DotNetPath restore ./YMM4Rainfall.sln --source https://api.nuget.org/v3/index.json --packages $buildSettings.WindowsSdkCache
./scripts/build.ps1 -Configuration Release @buildSettings
```

Release DLL は `src/YMM4Rainfall/bin/Release/net11.0-windows10.0.19041.0/YMM4Rainfall.dll` に生成されます。描画を含めて自動検証する場合は `./scripts/verify.ps1 -Configuration Release -Graphics @buildSettings` を実行します。スクリプトは YMM4 への DLL 配置を行いません。

配布用の Release DLL にビルド端末のパスが残らないよう、Release ではデバッグシンボル（PDB）を生成しません。デバッグシンボルが必要なときは Debug を使用してください。


[READMEへ戻る](../README.md)
