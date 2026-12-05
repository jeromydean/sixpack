# SixPack

<p align="center">
  <img src="assets/logo.png" alt="SixPack">
</p>

SixPack builds a sideload MSIX of Visual Studio 6 from files you already own. Point it at a folder, a disc image, or an archive. It hashes what it finds, tells you if anything is still missing, and packs a match into an MSIX you can sign and install.

SixPack is not Microsoft software. This repository does not contain Visual Studio, its service packs, or Microsoft artwork. You supply the files. SixPack only keeps the ones whose hashes match a published inventory.

Archives and disc images are read with 7-Zip, a separate library. InstallShield 3 archives are read with code translated from unshieldv3 and Deark. Packing and signing use `makeappx` and `signtool` from the Windows SDK Build Tools package, so a Windows SDK install is not required. Notices are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

The Visual Basic and Visual C++ package fixups are built from [psf/src](psf/src). `psf/src/build-fixup.cmd` compiles them into `psf`.
