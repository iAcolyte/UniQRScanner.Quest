param([Parameter(Mandatory)][string]$AndroidPlayer)
$ErrorActionPreference = 'Stop'
$build = Join-Path $PSScriptRoot 'build-camera'
$target = Join-Path $PSScriptRoot '../Runtime/Plugins/Android'
New-Item -ItemType Directory -Force "$build/classes",$target | Out-Null
& "$AndroidPlayer/OpenJDK/bin/javac.exe" --release 8 -classpath "$AndroidPlayer/SDK/platforms/android-35/android.jar" -d "$build/classes" "$PSScriptRoot/CameraStream.java" "$PSScriptRoot/Luma.java"
if ($LASTEXITCODE) { throw 'javac failed' }
$jar = "$AndroidPlayer/OpenJDK/bin/jar.exe"
& $jar cf "$build/classes.jar" -C "$build/classes" com
if ($LASTEXITCODE) { throw 'classes.jar failed' }
& $jar cf "$target/UniQRCamera.aar" -C $build classes.jar -C $PSScriptRoot AndroidManifest.xml -C $PSScriptRoot proguard.txt
if ($LASTEXITCODE) { throw 'AAR failed' }
