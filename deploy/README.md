# Deploy TrustSign trên máy ở nhà (Cloudflare Tunnel)

- Web: https://trustsign.id.vn
- API: https://api.trustsign.id.vn
- Mọi lệnh bên dưới là PowerShell, chạy trong `D:\KLTN\TrustSign.Api`. Mở Docker Desktop trước.
- Cần hai repo đặt cạnh nhau: `TrustSign.Api` và `TrustSign.Frontend`.

## Cấu hình ngoài máy

- Cloudflare: tunnel `trustsign`, hai route *Published application*:
  `api.trustsign.id.vn` → `http://api:8080`, `trustsign.id.vn` → `http://frontend:3000`.
- Firebase (đăng nhập Google): *Authorized domains* có `trustsign.id.vn`.
- SePay: webhook `https://api.trustsign.id.vn/api/subscription/webhooks/sepay`, xác thực **API Key**
  (bằng `Sepay__WebhookApiKey`), mã thanh toán tiền tố `TS` + 7 chữ số.

## 1. Kiểm tra tên miền

```powershell
nslookup -type=ns trustsign.id.vn 1.1.1.1
```

## 2. File cấu hình `deploy\.env` (chỉ làm lần đầu)

Chép file mẫu. **Chạy lại sẽ ghi đè file đã điền.**

```powershell
Copy-Item deploy\.env.example deploy\.env
```

```powershell
notepad deploy\.env
```

Tạo chuỗi ngẫu nhiên (mỗi biến bí mật dùng một chuỗi khác nhau):

```powershell
$b = New-Object byte[] 24; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); -join ($b | ForEach-Object { $_.ToString('x2') })
```

Liệt kê dòng còn chưa điền (chỉ in tên biến):

```powershell
Select-String -Path deploy\.env -Pattern '<|example\.com' | ForEach-Object { $_.Line.Split('=')[0] }
```

Kiểm tra token tunnel mà không in nội dung:

```powershell
$t = ((Get-Content deploy\.env | Where-Object { $_ -like 'TUNNEL_TOKEN=*' }) -split '=',2)[1]; "Do dai: $($t.Length) | Bat dau eyJ: $($t -clike 'eyJ*') | Co khoang trang: $($t -match '\s')"
```

## 3. Build và chạy

Chỉ chạy tunnel (khi Cloudflare đang đợi kết nối):

```powershell
docker compose -f deploy/docker-compose.home.yml up -d --no-deps cloudflared
```

Build và chạy toàn bộ (cũng là lệnh cập nhật sau khi đổi code hoặc biến `NEXT_PUBLIC_*`):

```powershell
docker compose -f deploy/docker-compose.home.yml up -d --build
```

Nạp lại `.env` cho API (không cần build):

```powershell
docker compose -f deploy/docker-compose.home.yml up -d api
```

Bản build lấy code đang mở trong hai repo. Kiểm tra nhánh và file chưa commit trước khi build:

```powershell
git status -sb
```

## 4. Kiểm tra

```powershell
docker compose -f deploy/docker-compose.home.yml ps
```

```powershell
docker compose -f deploy/docker-compose.home.yml logs --tail 50 api cloudflared frontend
```

```powershell
curl.exe https://api.trustsign.id.vn/health/ready
```

```powershell
docker compose -f deploy/docker-compose.home.yml logs --since 10m api | Select-String -Pattern 'SePay'
```

## 5. Sao lưu

Cần `postgres` và `api` đã được tạo (`postgres` đang chạy). Kết quả nằm ở `D:\TrustSignBackups\<ngày-giờ>`.

```powershell
powershell -ExecutionPolicy Bypass -File deploy\backup.ps1
```

- Gồm `database.dump`, `keys\`, `minio\` (tệp hiện hành), `storage\` (tệp trên ổ đĩa trước khi chuyển sang MinIO), `.env`.
- Thư mục có đuôi `.partial` là bản **hỏng**, không dùng.
- Chép ra ngoài máy này (ổ rời, hoặc cloud sau khi nén có mật khẩu). Trong đó có khóa bí mật và dữ liệu cá nhân.

## 6. Khôi phục

> **Lệnh `dropdb` xóa database hiện tại.** Sao lưu trước. Phần database đã thử khôi phục vào database tạm;
> phần chép lại `keys` và `storage` **chưa chạy thử**.

Trên máy mới: chép file `.env` của bản sao lưu vào `deploy\.env`, rồi chạy `up -d --build` trước.

```powershell
$b = 'D:\TrustSignBackups\TEN_THU_MUC'
```

```powershell
docker compose -f deploy/docker-compose.home.yml stop api
```

```powershell
docker cp "$b\database.dump" trustsign-home-postgres-1:/tmp/db.dump
```

```powershell
docker exec trustsign-home-postgres-1 sh -c 'dropdb -U $POSTGRES_USER --force $POSTGRES_DB && createdb -U $POSTGRES_USER $POSTGRES_DB && pg_restore -U $POSTGRES_USER -d $POSTGRES_DB --exit-on-error /tmp/db.dump && rm /tmp/db.dump'
```

```powershell
docker cp "$b\keys\." trustsign-home-api-1:/app/keys
```

```powershell
docker cp "$b\storage\." trustsign-home-api-1:/app/storage
```

Kho tệp MinIO (UID 65532), dừng MinIO trước khi chép:

```powershell
docker compose -f deploy/docker-compose.home.yml stop minio
```

```powershell
docker cp "$b\minio\." trustsign-home-minio-1:/data
```

```powershell
docker run --rm -v trustsign-home_minio:/m postgres:17-alpine chown -R 65532:65532 /m
```

```powershell
docker compose -f deploy/docker-compose.home.yml start minio
```

Trả quyền cho user chạy API (UID 1654):

```powershell
docker run --rm -v trustsign-home_keys:/k -v trustsign-home_storage:/s postgres:17-alpine chown -R 1654:1654 /k /s
```

```powershell
docker compose -f deploy/docker-compose.home.yml start api
```

## Không được làm

- `docker compose ... down -v`: cờ `-v` xóa database, khóa ký và file hợp đồng.
- Đổi `Media__TokenSecret` khi đã có dữ liệu: không giải mã được khóa CA, ảnh eKYC và **mọi hợp đồng đã lưu**.
- Đổi `POSTGRES_PASSWORD` trong `.env` sau lần chạy đầu: database vẫn giữ mật khẩu cũ.
- Commit `deploy\.env` hoặc thư mục sao lưu.

## Bài học Docker

- `-f` chọn file compose; `up -d` chạy nền; `--build` build lại image; `--no-deps` bỏ qua service phụ thuộc.
- Container tạo lại được, dữ liệu nằm trong **volume**.
- Trong mạng của compose, các service gọi nhau bằng tên (`api`, `postgres`), không dùng `localhost`.
- Lỗi hay gặp: tưởng sửa `.env` là đủ. Phải chạy `up -d` để container nhận giá trị mới.

## Chưa làm

- `.github/workflows/deploy.yml` vẫn deploy lên VPS qua SSH khi push `main`, sẽ lỗi vì không có VPS.
- Sao lưu tự động theo lịch.
