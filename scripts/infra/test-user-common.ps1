# Helpers shared by create-test-users.ps1 and reset-test-user-passwords.ps1. Nothing here runs on load.

function New-SecurePassword {
    <#
    .SYNOPSIS
        Generates a cryptographically random password meeting Entra complexity requirements.
    .DESCRIPTION
        Password contains uppercase, lowercase, digits, and special characters.
        Minimum 16 characters for strong security.
    #>
    $length = 24
    $upper = "ABCDEFGHJKLMNPQRSTUVWXYZ"
    $lower = "abcdefghjkmnpqrstuvwxyz"
    $digits = "23456789"
    $special = "!@#$%&*"

    # Ensure at least one of each category using a cryptographically secure RNG
    $password = ""
    $password += $upper[[System.Security.Cryptography.RandomNumberGenerator]::GetInt32($upper.Length)]
    $password += $lower[[System.Security.Cryptography.RandomNumberGenerator]::GetInt32($lower.Length)]
    $password += $digits[[System.Security.Cryptography.RandomNumberGenerator]::GetInt32($digits.Length)]
    $password += $special[[System.Security.Cryptography.RandomNumberGenerator]::GetInt32($special.Length)]

    # Fill remaining with random mix
    $allChars = $upper + $lower + $digits + $special
    for ($i = $password.Length; $i -lt $length; $i++) {
        $password += $allChars[[System.Security.Cryptography.RandomNumberGenerator]::GetInt32($allChars.Length)]
    }

    # Shuffle the password characters using a cryptographically secure Fisher-Yates shuffle
    $charArray = $password.ToCharArray()
    for ($i = $charArray.Length - 1; $i -gt 0; $i--) {
        $j = [System.Security.Cryptography.RandomNumberGenerator]::GetInt32($i + 1)
        $temp = $charArray[$i]
        $charArray[$i] = $charArray[$j]
        $charArray[$j] = $temp
    }
    return -join $charArray
}

# Each Azure CLI call is checked: a failure stops the script.
function Invoke-Az {
    $output = & az @args
    if ($LASTEXITCODE -ne 0) {
        throw "Azure CLI call failed (exit $LASTEXITCODE): az $($args -join ' ')"
    }
    $output
}

# Hands text to az in a file only the current user can read, and always removes the file.
function Invoke-WithSecretFile {
    param([string]$Content, [scriptblock]$Call)

    $file = [System.IO.Path]::GetTempFileName()
    try {
        if ($IsWindows) {
            $acl = [System.Security.AccessControl.FileSecurity]::new()
            $acl.SetAccessRuleProtection($true, $false)
            $acl.AddAccessRule([System.Security.AccessControl.FileSystemAccessRule]::new(
                    [System.Security.Principal.WindowsIdentity]::GetCurrent().User, 'FullControl', 'Allow'))
            Set-Acl -LiteralPath $file -AclObject $acl
        }
        else {
            [System.IO.File]::SetUnixFileMode($file, 'UserRead, UserWrite')
        }
        [System.IO.File]::WriteAllText($file, $Content)
        & $Call $file
    }
    finally {
        [System.IO.File]::Delete($file)
    }
}
