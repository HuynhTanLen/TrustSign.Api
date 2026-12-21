-- Xóa toàn bộ dữ liệu người dùng và doanh nghiệp, CHỈ GIỮ tài khoản quản trị (role = 'Admin').
-- Giữ lại: tài khoản admin và nhật ký admin không gắn doanh nghiệp, gói dịch vụ (plans), CA nội bộ (certificate_authorities).
-- Dùng cho môi trường test. Chạy trong một transaction: lỗi ở bất kỳ bước nào thì không có gì bị xóa.
-- Cách chạy (dev):
--   docker exec -i trustsign-postgres psql -U trustsign -d trustsign_db -v ON_ERROR_STOP=1 < scripts/xoa-du-lieu-tru-admin.sql

BEGIN;

CREATE TEMP TABLE keep_users ON COMMIT DROP AS
SELECT id FROM identity.users WHERE role = 'Admin';

-- Không có admin thì dừng: tránh xóa sạch rồi không đăng nhập lại được.
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM keep_users) THEN
        RAISE EXCEPTION 'Khong tim thay tai khoan Admin nao, huy toan bo.';
    END IF;
END $$;

-- Trước khi xóa: in số dòng mỗi bảng.
SELECT 'users (khong phai admin)' AS bang, count(*) FROM identity.users WHERE id NOT IN (SELECT id FROM keep_users)
UNION ALL SELECT 'tenants', count(*) FROM identity.tenants
UNION ALL SELECT 'contracts', count(*) FROM contract.contracts
UNION ALL SELECT 'templates', count(*) FROM contract.templates
UNION ALL SELECT 'subscriptions', count(*) FROM subscription.subscriptions
UNION ALL SELECT 'invoices', count(*) FROM subscription.invoices
UNION ALL SELECT 'audit_events', count(*) FROM audit.audit_events;

-- Hợp đồng (contract_signers xóa theo, cascade) và mẫu của doanh nghiệp.
DELETE FROM contract.contracts;
DELETE FROM contract.templates;

-- Chứng thư cấp cho người ký; giữ CA gốc.
DELETE FROM pki.issued_certificates;

-- Thuê bao, hóa đơn, giao dịch SePay.
DELETE FROM subscription.payment_transactions;
DELETE FROM subscription.invoices;
DELETE FROM subscription.subscriptions;

-- Doanh nghiệp: memberships trước, tenants sau (tenants chặn xóa user tạo ra nó).
DELETE FROM identity.memberships;
DELETE FROM identity.tenants;

DELETE FROM signing.saved_signatures WHERE user_id NOT IN (SELECT id FROM keep_users);

-- Nhật ký: chuỗi băm tính theo từng đối tượng, nên xóa cả chuỗi của đối tượng đã xóa không làm hỏng chuỗi còn lại.
DELETE FROM audit.audit_events
WHERE NOT (tenant_id IS NULL AND actor_user_id IN (SELECT id FROM keep_users));

-- Người dùng: token xác minh email, đặt lại mật khẩu, refresh token, Google, eKYC xóa theo (cascade).
DELETE FROM identity.users WHERE id NOT IN (SELECT id FROM keep_users);

-- Sau khi xóa: chỉ còn admin.
SELECT email, role FROM identity.users;

COMMIT;
