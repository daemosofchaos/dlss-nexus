# DLSS Nexus

![DLSS Nexus](app/Assets/Brand/nexus-mark.png)

**A simpler way to set up and manage DLSS 5 injection on Windows.**

DLSS Nexus brings community DLSS 5 / Neural Rendering add-ons, ReShade and optional DLSS5 Feeder support together in a guided setup app and game library. It helps you choose the right setup, review the files going into each game, keep track of installed components and launch your games from one place.

Instead of manually matching add-ons, copying runtimes and managing presets for every game, Nexus handles the setup and backups. The upstream add-ons and Feeder provide the injection technology when the game runs; Nexus makes them easier to install and manage.

## What it helps with

- **Set up DLSS 5 injection** for suitable DirectX 11 and DirectX 12 games, with a beta Feeder route for 64-bit DirectX 10 games.
- **Choose native DLSS or Feeder**, depending on whether the game already includes DLSS.
- **Choose add-on and DLSS-NR versions independently** under Advanced, including the previous ShortFuse build and original NVIDIA DLSS-NR 310.8.0.0.
- **Review changes before installing**, including which files will be installed, replaced or kept. Replaced files are backed up for recovery.
- **Track your game library**, with installed DLSS, ReShade and add-on versions alongside your in-game feature settings.
- **Launch games directly** from the library or the Ready screen after installation.

## Two ways to set up a game

### Games with native DLSS

If DLSS is already available in the game's graphics settings, Nexus can set up the Neural Rendering add-on using that native support. It prepares ReShade's shader files and a Nexus preset with effects disabled, without installing the Feeder add-on. Enable DLSS in the game, then configure Neural Rendering in the add-on panel.

Switching from Feeder? Review offers **Turn off Feeder for this setup**. Nexus backs up the active preset, disables its Feeder effect and keeps your other effects and settings when you install.

### Games without native DLSS

The optional **[DLSS5 Feeder](https://github.com/jlrouzies-fr/DLSS5-Feeder)** route supplies frame data through ReShade so compatible games without built-in DLSS can use the Neural Rendering add-on. Nexus installs the Feeder components and preset; you finish by selecting the game's scene-depth buffer and configuring the add-on in ReShade.

**DirectX 10 uses a different setup.** Nexus installs Feeder's 64-bit helper and puts its ReShade, Generic neural add-on and runtimes in a local `host64` folder. The default add-on is Generic v10.8.0; Generic v7.0.0-rc8 and Legacy v4.7 are also available. This beta route works at native resolution (DLAA), and its neural controls are in the helper panel rather than the game's ReShade panel.

This is not a universal upgrade for every game. Compatibility depends on the game, graphics API, GPU, driver and add-on. Nexus sets up Neural Rendering; it does not automatically add Super Resolution, Ray Reconstruction or Frame Generation to games that do not support those features.

## Injection components

DLSS Nexus uses the following components:

| Component | Version | Date | Used for |
|---|---|---|---|
| DLSS5 Feeder and matched `DLSS5_Feed.fx` | 1.19.0 | [11 October 2026](https://github.com/jlrouzies-fr/DLSS5-Feeder/releases/tag/v1.19.0) | Feeder setup |
| Feeder DX10 helper and `host64` executable | 1.19.0 | 11 October 2026 | DX10 Feeder setup |
| RenoDX DLSS5 Generic `renodx-dlss5.addon64` | v10.8.0 | 20 October 2026 | Default DX11/DX12 and DX10 helper |
| ShortFuse `renodx-dlss.addon64` | `0.2026.1016.1704` | 16 October 2026 | Selectable DX11/DX12 alternative |
| Previous ShortFuse `renodx-dlss.addon64` | `0.2026.1003.2333` | — | Selectable Standard DX11/DX12 alternative |
| RenoDX Generic `renodx-dlss5.addon64` | v7.0.0-rc8 | [23 September 2026](https://github.com/RankFTW/rhi-repo/releases/tag/renodx-dlss5-7.0.0-rc8) | Selectable DX10 helper alternative |
| Legacy RenoDX Generic `renodx-dlss5.addon64` | v4.7 | [1 September 2026](https://github.com/RankFTW/rhi-repo/releases/tag/renodx-dlss5-4.70) | Optional Legacy profile |
| DLSS Super Resolution `nvngx_dlss.dll` | `310.8.0.0` · NVIDIA-signed | [27 August 2026](https://github.com/RankFTW/rhi-repo/releases/tag/dlss-310.8.0) | Feeder setup; existing game runtime kept |
| DLSS Neural Rendering `nvngx_dlssnr.dll` — ShortFuse compatibility build | `310.9.16.0` · patched FP16 · **unsigned** | 16 October 2026 | Neural Rendering support for RTX 20/30/40 series |
| Original NVIDIA DLSS Neural Rendering `nvngx_dlssnr.dll` | `310.8.0.0` · NVIDIA-signed | — | Selectable alternative; not the patched FP16 compatibility build |
| GITC Uplift `gitc-uplift.addon64`, helper and marker shaders | v2.1.0 · **unsigned** | 26 November 2026 | Alternative add-on family |
| LumeniteFX `lumenite_Kernel.fx` | `2026.07.28` | 28 July 2026 | Downloaded for the Feeder motion-vector preset |

**Custom — testing** lets you select an add-on for native DLSS or Feeder setup. **GITC Uplift** installs a second, independent add-on family: Nexus writes `gitc-uplift.addon64`, its helper, the `Uplift.fx` marker and `UpliftMask.fx`, and keeps Uplift's neural runtime in the `GITC-Uplift` folder beside the add-on. Uplift cannot run beside RenoDX or ShortFuse, so switching families backs up and removes the previous family's files. ReShade and LumeniteFX are downloaded from their respective projects when needed and cached for later use. Review and Check status show the component versions installed for each game.

New setups use the default builds. A recognized installed choice is restored when reopening setup. Choosing a different version does not authorize replacement: existing neural runtimes are kept unless both replacement options are enabled. GPU and driver support may differ with the original NVIDIA runtime.

See **[component files and checksums](docs/SAFETY.md#package-components)** for the full list and setup details.

## Download and get started

**[Download the Windows installer or portable ZIP →](https://github.com/daemosofchaos/dlss-nexus/releases/latest)**

Both include the .NET runtime—no separate .NET installation is needed.

**[What's new in 1.3.0 →](docs/releases/1.3.0.md)** — GITC Uplift as a second add-on family, with clean family switching. Updating Nexus does not automatically replace files in your games.

1. Close the game and open **DLSS Nexus**.
2. Select it in **All games**, or use **Add game…** to choose its folder or executable.
3. Choose **Set up**, answer whether the game has native DLSS and review the file changes.
4. Install, then finish the in-game configuration using the **[getting-started guide](docs/GETTING-STARTED.md)**.

**Requirements:** Windows 10/11, a 64-bit game and a compatible NVIDIA GPU and driver. Native-DLSS setup supports DX11/DX12; Feeder setup also offers DX10 (beta). Static API detection is a hint—if the game can switch APIs or uses dynamic loading, choose its active DirectX version under **Advanced**.

**RTX 20, 30 and 40 series support:** Nexus includes ShortFuse's patched FP16 DLSS Neural Rendering runtime, providing Neural Rendering compatibility for these GeForce RTX generations.

> **Use only with suitable single-player games, never with anti-cheat.** The app and default patched neural runtime are unsigned; the original NVIDIA 310.8.0.0 alternative is signed.

## Your game library

**All games** lists detected installs; **Tracked** lists games you have checked or configured. Use **Check status** to refresh installed versions, and **Record in-game settings** to save your Super Resolution, Ray Reconstruction, Frame Generation and Neural Rendering settings.

“Installed” confirms component files, not active rendering. Feature settings are your local reports, not live telemetry; file or configuration changes mark those reports for rechecking.

**Launch game** starts the recorded executable. Games requiring launcher sign-in or custom launch options should still be started through their usual launcher.

## Credits

Nexus builds on the work of these projects and creators:

- **[DLSS5 Feeder](https://github.com/jlrouzies-fr/DLSS5-Feeder)** — **Jean-Laurent Rouzies (jlrouzies-fr)** and contributors, for the optional Feeder injection support. Its bridge work also credits **[NIGos](https://github.com/NIGos/dlss5-dx11-bridge)**.
- **[RenoDX / ShortFuse](https://github.com/clshortfuse/renodx)** — **ShortFuse (clshortfuse)** and the RenoDX contributors, for the ShortFuse DLSS add-ons and underlying modding framework. ShortFuse also provides the patched DLSS-NR runtime for RTX 20, 30 and 40 series cards.
- **Generic DLSS5 add-ons** — **Krish** and the **[RenoDX community](https://discord.gg/F6AUTeWJHM)**, for the Generic builds. The DX10 build is supplied through **[RHI / RankFTW](https://github.com/RankFTW/rhi-repo/releases/tag/renodx-dlss5-7.0.0-rc8)**, the provider referenced by Feeder's installer.
- **[GITC Uplift](https://github.com/ghostinthecamera/GITC-Uplift)** — **ghostinthecamera**, for the alternative Uplift add-on, its 64-bit helper and marker shaders.
- **[ReShade](https://reshade.me/)** — **Patrick Mours (crosire)** and contributors, for the graphics-injection and add-on framework.
- **[LumeniteFX](https://github.com/umar-afzaal/LumeniteFX)** — **Umar Afzaal / Afzaal (Kaidō)**, for the kernel and shader assets.
- **NVIDIA** — for DLSS technology and the original runtime components.

Credit for these technologies belongs to their creators. See **[Third-party notices](THIRD-PARTY-NOTICES.md)** for licenses, attribution and distribution terms.

## License

DLSS Nexus's own source code is licensed under the **[MIT License](LICENSE)**.

Third-party add-ons, shaders and runtimes retain their own licenses and distribution terms. See [Third-party notices](THIRD-PARTY-NOTICES.md) and the [included licences](licenses/) for NVIDIA, RenoDX, LumeniteFX, ReShade and other components.

## Help and development

[Compatibility and recovery](docs/SAFETY.md) · [Build and test](app/BUILD.md) · [Solution](app/Nexus.sln) · [Installer](build/Nexus.iss)

DLSS Nexus is an independent third-party app. It is not affiliated with or endorsed by NVIDIA or the upstream projects.
