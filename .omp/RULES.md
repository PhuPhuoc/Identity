# Hard rules

- `make init` depends on `make ensure-dotnet`, which runs `sudo dnf install -y dotnet-sdk-10.0`.
  Never run `init`, `ensure-dotnet`, or `make` targets that depend on them without explicit approval.
- The API must start without credentials in `appsettings.json`. Local values go in
  `appsettings.Development.json`; production values come from env vars
  (`ConnectionStrings__WriteDb`, `Mongo__ConnectionString`, `Jwt__SigningKey`, `Jwt__Issuer`,
  `Jwt__Audience`). Never add a fallback that hides a missing value.
- `src/Identity.Contracts` must never reference `Identity.Application`, and `Identity.Domain`
  must reference nothing. Violating either is an architectural break, not a style choice.
