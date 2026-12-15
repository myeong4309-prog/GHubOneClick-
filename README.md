# G HUB OneClick

## Source upload
Upload `GHubOneClick_완성본_소스패키지.zip` to the repository root. Do not extract it.

## Automated verification
A push containing the ZIP starts the Windows GitHub Actions workflow:
- Extracts the project archive.
- Runs the Python source-contract tests.
- Builds `GHubOneClick.exe` using the .NET Framework compiler.
- Publishes the executable as the `GHubOneClick-windows` workflow artifact.

Workflow file: `.github/workflows/ci.yml`

Automated checks do not replace testing on the target Windows PC, including boot-time launch and G HUB recovery behavior.
