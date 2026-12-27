# Makes the value for License:KeyPasswordHash on the License Server.
# Run: powershell -ExecutionPolicy Bypass -File scripts/new-key-password-hash.ps1
$secure = Read-Host "New key password" -AsSecureString
$password = (New-Object System.Net.NetworkCredential("", $secure)).Password
if ($password.Length -lt 10) { Write-Error "Use at least 10 characters."; exit 1 }

$salt = New-Object byte[] 16
$random = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$random.GetBytes($salt)

$iterations = 200000
$derive = New-Object System.Security.Cryptography.Rfc2898DeriveBytes($password, $salt, $iterations, [System.Security.Cryptography.HashAlgorithmName]::SHA256)
$hash = $derive.GetBytes(32)

"$iterations.$([Convert]::ToBase64String($salt)).$([Convert]::ToBase64String($hash))"
