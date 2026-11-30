# Browser dependency attribution

SignalR client @microsoft/signalr is pinned to 10.0.11 in CommerceFlow.Web/package.json and package-lock.json (registry tarball integrity retained). Its installed package declares MIT and source files carry .NET Foundation MIT headers, but the published package contains no full license file, including in dist/browser. This is an npm packaging omission, not another location that asset preparation should search or a reason to remove the check.

The full license in signalr/10.0.11/LICENSE.txt is copied verbatim from the matching official ASP.NET Core release:
https://raw.githubusercontent.com/dotnet/aspnetcore/v10.0.11/LICENSE.txt

provenance.json records version, upstream source, repository, locked tarball integrity and the SHA-256 of UTF-8/LF license text. The checksum binds the reviewed text; npm ci separately validates installed tarball integrity. Git newline conversion is normalized for checking the license. No license text is generated from an SPDX label or borrowed from another dependency.

prepare-web-assets.ps1 retains npm ci/install and normal security auditing. Its web-assets.ps1 helper checks declared/locked/installed package version, MIT declaration, repository, locked integrity, installed source attribution and reviewed license checksum before copying either file. The output is wwwroot/vendor/signalr/{signalr.min.js,LICENSE.txt}; byte hashes confirm each copied file. Package upgrades require an explicit attribution review and matching provenance update. The complete Phase9 verifier retains its separate mandatory npm audit and NuGet transitive audit.

Other existing vendored browser libraries retain their adjacent license files under wwwroot/lib. This document does not change those assets or claim that Node-only transitive dependencies are shipped in the browser bundle.
