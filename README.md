# SixPack

<p align="center">
  <img src="assets/logo.png" alt="SixPack">
</p>

**Run Visual Studio 6 Enterprise on Windows 10 and Windows 11, as a sideload MSIX.**

SixPack builds that package from discs and service packs you already own. Point it at a folder, a disc image, an archive, or an MSIX. It hashes what it finds, tells you if anything is still missing, and packs a complete match into an MSIX you can sign and sideload.

The catalog today is **Visual Studio 6 Enterprise**. Professional is the likely next edition. A Professional disc set is a different file list, so it will not fill this catalog.

## The problem

Visual Studio 6 setup is a late-1990s installer. On current 64-bit Windows it fails in ways people have been working around for years: 16-bit setup pieces, writes into system directories, and COM and DLL registration spread across the real machine. The usual advice is a stack of compatibility shims, manual file copies, and hope that the next Windows update does not undo it.

SixPack does not run that installer. It lays the finished Enterprise tree into an MSIX, with the registry the programs expect, and lets Windows host the package.

## What the package gives you

Windows runs the package in the MSIX sandbox. File and registry changes the programs make stay inside the package, instead of being written through the real Windows directories and the real registry. That is the isolation a normal Visual Studio 6 install never had. Removing the package removes that private copy of its files and registration.

This Enterprise package includes:

- Visual Basic 6.0
- Visual C++ 6.0
- Visual FoxPro 6.0
- Visual InterDev 6.0
- Visual SourceSafe 6.0
- Visual Modeler
- the common tools from that edition, such as Spy++, Depends, and Help Workshop

Small [package fixups](psf/src) go with Visual Basic, the Visual C++ IDE, and Visual Modeler, so those programs can open registry keys and resources that the sandbox would otherwise refuse. Their source is in `psf/src`.

The package logo is the SixPack suitcase. Each program's Start menu tile and file-type icon are taken from that program.

## What you need

- Your own licensed Visual Studio 6 Enterprise media, and the service packs that belong with it, including the Visual Basic 6 cumulative update. SixPack's match list names anything still missing.
- A 64-bit version of Windows that can sideload an MSIX.
- A code-signing certificate. SixPack can create a self-signed one, or open a PFX you already have. Windows installs the package only after that certificate is trusted for the machine.

## Build a package

1. On Options, leave the mouse-wheel add-in off unless you have `VB6IDEMouseWheelAddin.dll` from KB 837910. Turning it on registers that DLL and loads it when Visual Basic starts. Leave the Processor Pack off unless you have `vcpp5.exe`. Turning it on takes the intrinsic headers, samples, and compiler back end from that installer.
2. Add the discs, service packs, and any other folders, archives, or MSIX packages on the Sources step.
3. Run the match. SixPack compares hashes to the published catalog and lists what is still missing.
4. Create or open a signing certificate.
5. Build. A complete match is packed as `VisualStudio6Enterprise.msix` and signed with your PFX. The package version is on this screen and defaults to 1.0.0.0. Windows updates an installed package when that version is higher. Opening the package shows a dark install window with a gold accent and the suitcase centered. SixPack shows the path and can open that folder.

The signed file is written to the output folder, `%LOCALAPPDATA%\SixPack\build` unless you choose another one.

## What this repository contains

SixPack is an independent project. This repository contains no Visual Studio product files, service packs, or Microsoft artwork. The catalog is hashes, sizes, and paths. SixPack keeps a file only when its hash matches that list.

Archives and disc images are read with 7-Zip. InstallShield 3 archives are read with code translated from unshieldv3 and Deark. Packing and signing use `makeappx` and `signtool` from the Windows SDK Build Tools package, so a Windows SDK install is not required. Notices are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Build SixPack

SixPack targets .NET 10. From this directory:

```
dotnet run --project src/SixPack/SixPack.csproj
```

## Publish a release

From this directory, the win-x64 profile builds a self-contained folder:

```
dotnet publish src/SixPack/SixPack.csproj -c Release -p:PublishProfile=win-x64
```

The folder is `src/SixPack/bin/Release/net10.0/win-x64/publish`. `SixPack.exe` is version 1.0.0.0 and contains the .NET runtime, Avalonia, and Skia. `x64\7z.dll`, the Windows SDK tools, and `psf` stay separate files beside it, with `LICENSE`, `THIRD-PARTY-NOTICES.md`, and `third-party`.

## License

[MIT](LICENSE). Copyright (c) 2026 jeromydean.
