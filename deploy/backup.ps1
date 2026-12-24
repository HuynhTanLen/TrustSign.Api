# Sao luu ban chay tren may nha (docker-compose.home.yml): database, khoa ky, file hop dong va .env.
# Viet khong dau vi Windows PowerShell 5.1 doc sai UTF-8 khong BOM. Cach khoi phuc: deploy/README.md.
# Thu muc sao luu chua BI MAT va du lieu ca nhan: khong dua vao git, khong chia se.
param(
    [string]$Destination = 'D:\TrustSignBackups',
    [switch]$SkipEnv # bo qua .env (ban sao luu khi do KHONG du de giai ma khoa CA va anh eKYC)
)
$ErrorActionPreference = 'Stop'

function Invoke-Docker {
    & docker @args
    if ($LASTEXITCODE -ne 0) { throw "Lenh that bai: docker $($args -join ' ')" }
}

function Get-ServiceContainer([string]$Service) {
    $id = Invoke-Docker ps -aq --filter 'label=com.docker.compose.project=trustsign-home' --filter "label=com.docker.compose.service=$Service"
    if (-not $id) { throw "Khong thay container '$Service'. Da chay docker compose up chua?" }
    return $id
}

$envFile = Join-Path $PSScriptRoot '.env'
if (-not $SkipEnv -and -not (Test-Path $envFile)) { throw "Khong thay $envFile" }
$postgres = Get-ServiceContainer 'postgres'
$api = Get-ServiceContainer 'api'
$minio = Invoke-Docker ps -aq --filter 'label=com.docker.compose.project=trustsign-home' --filter 'label=com.docker.compose.service=minio'
if (-not $minio) { Write-Warning 'Chua co container minio: chi sao luu tep tren o dia. Binh thuong neu chua chuyen sang MinIO.' }

# Ghi vao thu muc .partial, chi doi ten khi moi buoc thanh cong: thu muc khong co duoi .partial la ban day du.
$final = Join-Path $Destination (Get-Date -Format 'yyyyMMdd-HHmmss')
$work = "$final.partial"
New-Item -ItemType Directory -Force $work | Out-Null

# Database truoc, file sau: moi file ma database nhac toi deu da co tren dia.
# Dump trong container roi chep ra, vi dau ">" cua PowerShell 5.1 lam hong file nhi phan.
Invoke-Docker exec $postgres sh -c 'pg_dump -U $POSTGRES_USER -d $POSTGRES_DB -Fc -f /tmp/backup.dump && pg_restore --list /tmp/backup.dump > /dev/null'
Invoke-Docker cp -q "${postgres}:/tmp/backup.dump" (Join-Path $work 'database.dump')
Invoke-Docker exec $postgres rm /tmp/backup.dump

Invoke-Docker cp -q "${api}:/app/keys" (Join-Path $work 'keys')
Invoke-Docker cp -q "${api}:/app/storage" (Join-Path $work 'storage')
if ($minio) {
    Invoke-Docker cp -q "${minio}:/data" (Join-Path $work 'minio')
    if (-not (Test-Path (Join-Path $work 'minio\trustsign'))) { throw 'Ban sao luu thieu bucket minio\trustsign' }
}
if (-not (Test-Path (Join-Path $work 'keys\signing-key.pem'))) { throw 'Ban sao luu thieu keys\signing-key.pem' }

if (-not $SkipEnv) { Copy-Item $envFile (Join-Path $work '.env') }

# shortcut: khong tu xoa ban cu, them khi o dia bat dau day.
Rename-Item $work (Split-Path $final -Leaf)
Write-Host "Da sao luu vao $final"
