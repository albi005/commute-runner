{
  description = "Real-time Schönherz <-> Alpha-Vet commute runner (Blazor Server)";

  inputs = {
    nixpkgs.url = "github:NixOS/nixpkgs/nixos-26.05";
  };

  outputs =
    { self, nixpkgs }:
    let
      system = "x86_64-linux";
      pkgs = import nixpkgs { inherit system; };
      commute-runner = pkgs.buildDotnetModule {
        pname = "commute-runner";
        version = "0.1.0-${self.shortRev or "dirty"}";

        src = ./.;

        projectFile = "CommuteApp.csproj";
        dotnet-sdk = pkgs.dotnetCorePackages.sdk_10_0;
        dotnet-runtime = pkgs.dotnetCorePackages.aspnetcore_10_0;
        executables = [ "CommuteApp" ];

        nugetDeps = pkgs.mkNugetDeps {
          name = "commute-runner";
          nugetDeps = _: [ ];
        };

        # ASP.NET Core serves wwwroot relative to DOTNET_CONTENTROOT.
        makeWrapperArgs = [
          "--set"
          "DOTNET_CONTENTROOT"
          "${placeholder "out"}/lib/commute-runner"
        ];

        runtimeDeps = [
          pkgs.openssl
          pkgs.icu
        ];

        meta.mainProgram = "CommuteApp";
      };
    in
    {
      packages.${system} = {
        default = commute-runner;
        inherit commute-runner;
      };

      devShells.${system}.default = pkgs.mkShell {
        packages = [
          pkgs.dotnetCorePackages.sdk_10_0
        ];
      };
    };
}
