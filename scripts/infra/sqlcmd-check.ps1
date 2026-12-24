# Database access is granted with the current (Go) sqlcmd, which signs in with the Azure CLI login.
# The older ODBC sqlcmd cannot do that. Only the Go one knows --version.
function Assert-GoSqlcmd {
    $found = [bool](Get-Command sqlcmd -ErrorAction SilentlyContinue)
    if ($found) {
        $global:LASTEXITCODE = 0
        sqlcmd --version *> $null
        $found = $LASTEXITCODE -eq 0
    }
    if (-not $found) {
        throw ('Database access needs the Go sqlcmd (https://aka.ms/go-sqlcmd); it is missing or is the older ODBC one. ' +
            'Install it, or run deploy-environment.ps1 with -SkipSqlAccess and grant the access by hand.')
    }
}
