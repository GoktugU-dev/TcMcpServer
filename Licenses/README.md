# Third-party licenses

- Beckhoff.TwinCAT.Ads and its Abstractions, ConfigurationProviders and Server packages use [the Beckhoff ADS MIT license](Beckhoff-ADS-MIT.txt).
- Microsoft.Extensions and System packages from .NET use [the .NET runtime MIT license](Dotnet-Runtime-MIT.txt) and [third-party notices](Dotnet-Third-Party-Notices.txt).
- Microsoft.Extensions.AI.Abstractions uses [the .NET extensions MIT license](Dotnet-Extensions-MIT.txt) and [third-party notices](Dotnet-Extensions-Third-Party-Notices.txt).
- System.Reactive uses [the Reactive Extensions MIT license](Reactive-MIT.txt).
- ModelContextProtocol and ModelContextProtocol.Core use [the upstream license](MCP-Apache-2.0.txt) and [third-party notices](MCP-Third-Party-Notices.txt).

Visual Studio and TwinCAT XAE automation use the customer's own IDE installation.
HMI project generation uses templates and packages from the customer's own
TwinCAT HMI Engineering installation. Generated HMI projects remain subject
to the terms of that installation and of any other assets included in the
generated project. Set the generated control package's author and licensing
metadata before distributing it.

## TwinCAT HMI templates and branding

The generator reads templates from the local TwinCAT HMI Engineering
installation. This repository does not distribute Beckhoff HMI templates,
logos or icons. The ADS MIT license covers the ADS packages listed above.
It does not grant rights to redistribute HMI templates or use Beckhoff
branding. Check the terms for your installed version and any included
assets before sharing a generated project.
