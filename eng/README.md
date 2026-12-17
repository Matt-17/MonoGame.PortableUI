# Engine Scripts

Run `./eng/build-effects.ps1` from the repository root (on Windows) after editing a shader in `src/MonoGame.PortableUI/Shaders` or `src/MonoGame.PortableUI.Effects/src`.

It compiles every `.fx` twice: `.ogl.mgfxo` for OpenGL (DesktopGL, Android) and `.dx11.mgfxo` for DirectX 11 (WindowsDX). The core embeds its shaders from `src/MonoGame.PortableUI/Shaders`, the optional effects package (`CodeIX.PortableUI.Effects`) those in `src/MonoGame.PortableUI.Effects/compiled`; each target framework embeds only its backend's files. Runtime effect loading is best-effort; PortableUI falls back to CPU paths when an effect is missing or rejected by the graphics device.
