param(
    [string]$Configuration = "Release"
)

# Compiles every shader for OpenGL (*.ogl.mgfxo: DesktopGL, Android) and DirectX 11 (*.dx11.mgfxo: WindowsDX).
# The DirectX profile needs Windows. Shaders pick their model with PS_SHADERMODEL (ps_3_0 on OpenGL, ps_4_0 on DirectX).

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

dotnet tool restore

$sets = @(
    @{ Source = Join-Path $root "src/MonoGame.PortableUI/Shaders"; Output = Join-Path $root "src/MonoGame.PortableUI/Shaders" },
    @{ Source = Join-Path $root "src/MonoGame.PortableUI.Effects/src"; Output = Join-Path $root "src/MonoGame.PortableUI.Effects/compiled" }
)

foreach ($set in $sets) {
    New-Item -ItemType Directory -Force -Path $set.Output | Out-Null
    foreach ($shader in Get-ChildItem -Path $set.Source -Filter *.fx) {
        $name = $shader.BaseName
        dotnet mgfxc $shader.FullName (Join-Path $set.Output "$name.ogl.mgfxo") /Profile:OpenGL
        if ($LASTEXITCODE -ne 0) { throw "mgfxc failed for $name (OpenGL)" }
        dotnet mgfxc $shader.FullName (Join-Path $set.Output "$name.dx11.mgfxo") /Profile:DirectX_11
        if ($LASTEXITCODE -ne 0) { throw "mgfxc failed for $name (DirectX 11)" }
    }
}
