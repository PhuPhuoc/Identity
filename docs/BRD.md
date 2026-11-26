# BRD — Identity Service

> **Trạng thái:** Draft 0.1 — tài liệu để đọc dần và làm rõ, **chưa phải cam kết cuối cùng**.
> **Ngày:** 2026-11-26
> **Liên quan:** `ARCHITECTURE.md`, `.omp/AGENTS.md`
> **Cách dùng:** mỗi yêu cầu/câu hỏi có mã ID. Khi chưa hiểu hoặc muốn đổi, chỉ cần ghi lại mã đó (ví dụ `Q-03`, `BR-TOKEN-04`) để bàn ở session sau.

---

## Mục lục

- [0. Cách đọc tài liệu](#0-cách-đọc-tài-liệu)
- [1. Bối cảnh](#1-bối-cảnh)
- [2. Mục tiêu và tiêu chí thành công](#2-mục-tiêu-và-tiêu-chí-thành-công)
- [3. Phạm vi](#3-phạm-vi)
- [4. Actor và khái niệm](#4-actor-và-khái-niệm)
- [5. Yêu cầu nghiệp vụ](#5-yêu-cầu-nghiệp-vụ)
- [6. Luồng nghiệp vụ](#6-luồng-nghiệp-vụ)
- [7. Mô hình dữ liệu khái niệm](#7-mô-hình-dữ-liệu-khái-niệm)
- [8. Hợp đồng tích hợp microservice](#8-hợp-đồng-tích-hợp-microservice)
- [9. Yêu cầu phi chức năng](#9-yêu-cầu-phi-chức-năng)
- [10. Quyết định đề xuất](#10-quyết-định-đề-xuất)
- [11. Câu hỏi mở](#11-câu-hỏi-mở)
- [12. Lộ trình dự kiến](#12-lộ-trình-dự-kiến)
- [13. Tiêu chí nghiệm thu](#13-tiêu-chí-nghiệm-thu)
- [14. Rủi ro](#14-rủi-ro)
- [15. Thuật ngữ](#15-thuật-ngữ)
- [Phụ lục A — Redis key schema](#phụ-lục-a--redis-key-schema)
- [Phụ lục B — JWT claims](#phụ-lục-b--jwt-claims)
- [Phụ lục C — Quy ước permission](#phụ-lục-c--quy-ước-permission)
- [Phụ lục D — Mã lỗi](#phụ-lục-d--mã-lỗi)
- [Phụ lục E — Gợi ý cho session sau](#phụ-lục-e--gợi-ý-cho-session-sau)

---

## 0. Cách đọc tài liệu

Tài liệu có hai lớp:

1. **Nghiệp vụ** — mục 1 đến 6, 10, 11: đọc trước để chốt hành vi.
2. **Kỹ thuật** — mục 7, 8, 9 và phụ lục: đọc sau, khi đã hiểu nghiệp vụ.

Nhãn trạng thái dùng trong tài liệu:

| Nhãn | Ý nghĩa |
|---|---|
| `[ĐỀ XUẤT]` | Có lý do và nên chọn, nhưng chưa phải quyết định cuối |
| `[CHƯA CHỐT]` | Cần người quyết định trả lời |
| `[CẦN LÀM RÕ]` | Chưa đủ thông tin để thiết kế |
| `Must` | Bắt buộc cho phiên bản đầu |
| `Should` | Nên có, có thể sang phase sau |
| `Could` | Có thì tốt, không có vẫn chạy |

Nếu chỉ có 15 phút, đọc mục 2, 3, 5.2, 5.4 và 11.

---

## 1. Bối cảnh

Identity là service dùng chung cho nhiều microservice. Mỗi service mới không muốn tự viết login, token, phân quyền. Identity đóng vai trò **nhà phát hành danh tính** (identity provider) và **nguồn sự thật cho quyền** (authorization source of truth).

Mục tiêu định tính: một service mới tích hợp trong vòng **một ngày**, chỉ cần:

1. Đọc discovery document và JWKS.
2. Validate JWT bằng public key.
3. Khai báo permission của service mình.
4. Dùng SDK/policy để kiểm tra permission.

Service đó **không** được đọc trực tiếp database hay Redis của Identity.

### 1.1 Hiện trạng repo

Repo hiện là scaffold, chưa có domain code:

- `IdentityDbContext` chưa có `DbSet`: `src/Identity.Infrastructure.Persistence/IdentityDbContext.cs:5-12`.
- JWT đang validate bằng một symmetric key chung: `host/Identity.Api/DependencyInjection.cs:31-46`.
- Audience chỉ có một giá trị: `host/Identity.Api/appsettings.json:5-8`.
- Redis chỉ qua `IDistributedCache`: `src/Identity.Infrastructure.Cache/DependencyInjection.cs:8-24`.
- Pipeline chưa có rate limiter: `host/Identity.Api/Program.cs:19-29`.
- Redis dev là một instance AOF: `docker-compose.yml:30-34`.
- Test hiện chỉ có `ValidationBehaviorTests`: `tests/Identity.UnitTests/ValidationBehaviorTests.cs:8-18`.

Vì vậy tài liệu này mô tả **thiết kế từ đầu**, không phải mô tả code đã có.

### 1.2 Vấn đề cần giải

| Vấn đề | Hậu quả nếu không giải |
|---|---|
| Resource service phải copy signing key | Không scale, không rotate key, lộ key là lộ tất cả |
| Refresh token không có family | Kẻ trộm RT dùng được lâu, không phát hiện replay |
| Rate limit lưu trong memory từng instance | Scale 2 instance là giới hạn gấp đôi |
| Permission hardcode trong code | Admin không tự cấu hình được, mỗi lần đổi phải deploy |
| Không có audit | Không biết ai đổi quyền, ai login thất bại, token có bị replay không |

---

## 2. Mục tiêu và tiêu chí thành công

### 2.1 Mục tiêu

| ID | Mục tiêu | Đo bằng |
|---|---|---|
| G-01 | Tái sử dụng cho 80–90% microservice | Số service tích hợp không phải sửa Identity |
| G-02 | Access token stateless, refresh token stateful theo family | Có thể revoke session, phát hiện replay |
| G-03 | Rate limit nhất quán khi scale ngang | Hai instance dùng chung một bộ đếm |
| G-04 | Admin tự tạo role/permission trên UI/API | Không cần deploy khi thêm quyền |
| G-05 | Có audit cho hành vi bảo mật | Truy vết được login, replay, đổi quyền |
| G-06 | Resource service tích hợp qua chuẩn OIDC/JWKS | Không phụ thuộc ngôn ngữ hay DB của Identity |

### 2.2 Tiêu chí thành công của phiên bản đầu

- [ ] Một service .NET mới validate được AT bằng JWKS, không dùng chung secret.
- [ ] Refresh xoay RT; RT cũ bị replay thì family bị revoke.
- [ ] Hai request refresh song song trong grace window không làm logout oan.
- [ ] Rate limit đúng khi chạy 2 instance Identity.
- [ ] Admin tạo permission/role mới mà không sửa code Identity.
- [ ] Mọi thay đổi quyền và replay token đều có audit event.
- [ ] `dotnet build` 0 warning, `dotnet test` xanh.

---

## 3. Phạm vi

### 3.1 Trong phạm vi phiên bản đầu

| Nhóm | Nội dung |
|---|---|
| Đăng nhập | Email/username + password; session; logout |
| Token | JWT AT bất đối xứng; RT opaque; token family; rotation; replay detection |
| Chuẩn | Discovery, JWKS, token endpoint, revoke; PKCE cho client public nếu cần |
| Phân quyền | RBAC: permission catalog, role, gán role, direct grant (cân nhắc) |
| Quản trị | Admin API quản lý user/role/permission/session |
| Rate limit | Theo IP, user, client, account; lưu Redis |
| Audit | Login, refresh, replay, thay đổi quyền, hành động admin |
| Vận hành | Health check, logging, metrics cơ bản, key rotation |

### 3.2 Ngoài phạm vi phiên bản đầu (dự kiến)

| Nội dung | Ghi chú |
|---|---|
| ABAC đầy đủ (điều kiện theo thuộc tính) | Để phase sau; RBAC trước |
| SCIM provisioning | Chưa cần |
| Social login (Google/Entra) | `[CHƯA CHỐT]` — xem Q-06 |
| WebAuthn/passwordless | Phase sau |
| Admin UI hoàn chỉnh | `[CHƯA CHỐT]` — API trước hay làm UI luôn, xem Q-08 |
| Multi-tenant | `[CHƯA CHỐT]` — xem Q-02; nếu có thì phải làm từ đầu |
| Email delivery | Cần cho reset password/verify; có thể phase 2 |
| Billing, subscription | Không thuộc Identity |

### 3.3 Ràng buộc kiến trúc

Tuân thủ `ARCHITECTURE.md` và `.omp/AGENTS.md`. Tài liệu này **không lặp lại** dependency rules, coding style hay quy tắc cấu hình; các quy tắc đó vẫn giữ nguyên.

---

## 4. Actor và khái niệm

### 4.1 Actor

| Actor | Mô tả | Quyền chính |
|---|---|---|
| End user | Người dùng cuối | Login, logout, xem/revoke session của mình |
| Admin | Quản trị viên | Quản lý user, role, permission, session, audit |
| M2M client | Service gọi service | Client credentials, scope |
| Resource service | Service cần bảo vệ | Validate AT, enforce permission |
| Identity | Service này | Phát hành token, quản lý quyền, audit |
| Operator | Người vận hành | Deploy, monitor, rotate key, xử lý sự cố |

### 4.2 Khái niệm cốt lõi

- **AT (access token):** JWT ngắn hạn, stateless, dùng để gọi API.
- **RT (refresh token):** token dài hạn, stateful, dùng để lấy AT mới.
- **Family:** một chuỗi RT bắt đầu từ một lần login trên một thiết bị. Mỗi lần refresh tạo generation mới.
- **Permission:** hành động cụ thể, ví dụ `orders:read`.
- **Role:** tập permission, ví dụ `order-manager`.
- **PEP (policy enforcement point):** nơi kiểm tra quyền, thường là resource service.
- **PDP (policy decision point):** nơi quyết định quyền, có thể là Identity.
- **`pver`:** phiên bản quyền của user; tăng khi role/permission thay đổi.

---

## 5. Yêu cầu nghiệp vụ

### 5.1 Đăng nhập và phiên

| ID | Yêu cầu | Mức | Ghi chú |
|---|---|---|---|
| BR-AUTH-01 | User đăng nhập bằng email/username + password | Must | Trả AT + RT |
| BR-AUTH-02 | Mỗi lần login tạo một family mới | Must | Family gắn với thiết bị/client |
| BR-AUTH-03 | Logout revoke family hiện tại | Must | Các thiết bị khác không bị ảnh hưởng |
| BR-AUTH-04 | User xem và revoke các session của mình | Should | Có thể phase 2 |
| BR-AUTH-05 | Admin revoke session của user | Should | Dùng khi nghi ngờ lộ token |
| BR-AUTH-06 | Tài khoản bị disable thì revoke toàn bộ session | Must | Kiểm tra khi login/refresh |
| BR-AUTH-07 | Password policy, chống brute force, không lộ user tồn tại | Must | Cùng response cho sai email/sai password |
| BR-AUTH-08 | MFA TOTP | Should | Phase 2 nếu chưa cần |
| BR-AUTH-09 | Password reset, email verification | Could | Phase 2; cần email provider |
| BR-AUTH-10 | Client credentials cho M2M | Should | Không dùng RT cho M2M |
| BR-AUTH-11 | Key rotation có `kid`, publish JWKS | Must | Key cũ còn hiệu lực đến khi AT cũ hết hạn |
| BR-AUTH-12 | AT có TTL ngắn, cấu hình được | Must | Đề xuất 5–15 phút |
| BR-AUTH-13 | Đổi mật khẩu revoke các session cũ | Should | Trừ session hiện tại nếu muốn |
| BR-AUTH-14 | Tự đăng ký tài khoản | `[CHƯA CHỐT]` | Xem Q-10 |

### 5.2 Token family

Đây là phần quan trọng nhất của bảo mật phiên.

| ID | Quy tắc | Mức |
|---|---|---|
| BR-TOKEN-01 | RT là opaque, không chứa thông tin nhạy cảm đọc được | Must |
| BR-TOKEN-02 | RT chỉ dùng một lần; mỗi refresh tạo generation mới | Must |
| BR-TOKEN-03 | RT cũ bị replay thì revoke toàn bộ family | Must |
| BR-TOKEN-04 | Replay phải tạo audit event và trả 401 | Must |
| BR-TOKEN-05 | AT đang lưu hành vẫn dùng được đến khi hết hạn sau khi revoke family | Must | Đúng với mô hình stateless |
| BR-TOKEN-06 | Có grace window 5–10 giây cho refresh song song | Should | Tránh logout oan; cấu hình được |
| BR-TOKEN-07 | RT có idle timeout và absolute timeout | Must | Ví dụ 7–14 ngày và 30–90 ngày |
| BR-TOKEN-08 | Không lưu RT nguyên văn trong log/DB | Must |
| BR-TOKEN-09 | Revoke all session khi cần | Should | Duyệt danh sách family của user |
| BR-TOKEN-10 | RT gắn với client/device | `[CẦN LÀM RÕ]` | Có thể làm sau; xem Q-14 |

**Giải thích bằng lời:**

- AT giống thẻ ra vào có hạn vài phút.
- RT giống phiếu gia hạn. Mỗi lần gia hạn, phiếu cũ bị thu hồi và cấp phiếu mới.
- Nếu ai đó đưa phiếu cũ, hệ thống biết phiếu đã bị dùng → khóa cả family.
- Family = một lần login trên một thiết bị, không phải toàn bộ tài khoản.

**Vì sao không chỉ lưu “RT có tồn tại hay không”:**

Nếu xoá RT cũ và chỉ kiểm tra key không tồn tại, hệ thống không phân biệt được:

- RT cũ bị kẻ gian replay.
- Token rác do ai đó gửi bừa.

Cả hai đều “không tồn tại”. Muốn phát hiện replay, cần biết token đó **từng thuộc family nào**. Có hai cách:

1. Lưu hash của mọi RT đã dùng (tombstone) — tốn bộ nhớ theo số lần refresh.
2. Cho RT mang `familyId` + `generation` + `MAC` — chỉ cần lưu generation hiện tại. Đề xuất cách 2.

### 5.3 Rate limit

| ID | Yêu cầu | Mức | Ghi chú |
|---|---|---|---|
| BR-RL-01 | Rate limit dùng chung state giữa các instance | Must | Redis, không dùng memory |
| BR-RL-02 | Có policy theo IP, user, client, account | Must | Login phải giới hạn cả IP lẫn account |
| BR-RL-03 | Trả 429 kèm `Retry-After` | Must | Không trả 500 |
| BR-RL-04 | Ngưỡng cấu hình được, không cần deploy | Must | Ví dụ qua appsettings/env |
| BR-RL-05 | Có fail-open/fail-closed theo từng policy | Must | Login fail-closed; API đọc có thể fail-open |
| BR-RL-06 | Có metric số request bị chặn | Should | Phục vụ điều tra |
| BR-RL-07 | Không chặn health check và internal | Must | Tránh health check đỏ |
| BR-RL-08 | Không khóa tài khoản vĩnh viễn | Must | Dễ bị DoS; dùng delay tăng dần |

**Giải thích:**

- Rate limit không phải “đếm trong RAM của từng pod”. Nếu 2 pod, mỗi pod đếm riêng thì giới hạn thực tế gấp đôi.
- Cần một thuật toán chạy atomic trên Redis. Đề xuất GCRA hoặc token bucket.
- Login nên giới hạn theo cả IP và account: kẻ tấn công đổi IP vẫn bị chặn theo account; nhiều account từ một IP vẫn bị chặn theo IP.
- Không khóa vĩnh viễn vì kẻ tấn công có thể cố tình khóa tài khoản người khác.

### 5.4 RBAC động

| ID | Yêu cầu | Mức | Ghi chú |
|---|---|---|---|
| BR-RBAC-01 | Permission là dữ liệu, admin tạo/sửa được | Must | Không hardcode enum |
| BR-RBAC-02 | Mỗi service đăng ký permission catalog của mình | Must | Ví dụ `orders:read` |
| BR-RBAC-03 | Admin tạo role và gán permission | Must | Role là túi permission |
| BR-RBAC-04 | Admin gán role cho user | Must | Có thể thêm direct grant sau |
| BR-RBAC-05 | Tính được effective permission của user | Must | Hợp của các role + grant |
| BR-RBAC-06 | Thay đổi quyền làm tăng `pver` | Must | Để invalidate cache/token |
| BR-RBAC-07 | Resource service enforce bằng permission, không bằng role name | Must | `[Authorize(Roles="Admin")]` không đủ |
| BR-RBAC-08 | Permission code bất biến; tên hiển thị được sửa | Must | Tránh vỡ policy |
| BR-RBAC-09 | Xoá permission là soft delete; role system không xoá được | Must | Giữ audit |
| BR-RBAC-10 | Không được xoá admin cuối cùng | Must | Tránh mất quyền quản trị |
| BR-RBAC-11 | Mọi thay đổi quyền có audit | Must | Ai, khi nào, trước/sau |
| BR-RBAC-12 | Hỗ trợ multi-tenant | `[CHƯA CHỐT]` | Xem Q-02 |

**Điểm quan trọng nhất:**

Admin có thể tạo permission trên UI, nhưng **code enforce phải biết permission đó**. Ví dụ:

- Admin tạo `orders:export`.
- Endpoint export phải gọi `HasPermission("orders:export")`.
- Nếu không endpoint nào kiểm tra, permission đó chỉ là dữ liệu trang trí.

Vì vậy cần cơ chế **service đăng ký catalog**. Admin chỉ ghép role từ những permission đã đăng ký (hoặc permission custom nằm trong namespace của service).

Hai hướng enforce:

| Hướng | Cách làm | Ưu | Nhược |
|---|---|---|---|
| Claims | Nhét permission vào JWT | Nhanh, không gọi mạng | Token to, chậm cập nhật |
| Introspection/PDP | Resource service hỏi Identity mỗi lần | Cập nhật tức thời | Identity thành điểm nghẽn |
| Hybrid | JWT có `roles` + `pver`; cache permission theo `pver` | Cân bằng | Phức tạp hơn một chút |

Đề xuất Hybrid cho phiên bản sau MVP; MVP có thể dùng claims nếu số permission ít.

### 5.5 Quản trị và audit

| ID | Yêu cầu | Mức | Ghi chú |
|---|---|---|---|
| BR-ADM-01 | Admin đầu tiên tạo bằng CLI/seed, không qua API public | Must | Không có mật khẩu mặc định |
| BR-ADM-02 | Admin API bảo vệ bằng permission `identity:admin` | Must | Không dùng role name trong code |
| BR-ADM-03 | Admin tạo/disable/reset user | Must | Reset password nên revoke session |
| BR-ADM-04 | Admin xem/revoke session của user | Should | Cần cho sự cố |
| BR-ADM-05 | Admin xem audit log | Should | Có filter theo user/thời gian/event |
| BR-AUD-01 | Audit login success/failure | Must | Không ghi password/token |
| BR-AUD-02 | Audit refresh, replay, revoke | Must | Ghi familyId, userId, IP, user-agent |
| BR-AUD-03 | Audit thay đổi role/permission | Must | Trước/sau, actor |
| BR-AUD-04 | Audit hành động admin | Must | Ai làm gì, khi nào |
| BR-AUD-05 | Audit append-only, có retention | Must | `[CHƯA CHỐT]` thời gian giữ |

---

## 6. Luồng nghiệp vụ

### 6.1 Đăng nhập

```
Client -> Identity: POST /auth/login
Identity -> Redis: rate limit (IP + account)
Identity -> Postgres: verify user/password
Identity -> Redis: create family gen=0
Identity -> Client: AT + RT
```

1. Kiểm tra rate limit trước khi verify password.
2. Nếu sai, trả cùng một lỗi cho email không tồn tại và password sai.
3. Nếu user bị disable, từ chối.
4. Tạo family mới, generation = 0.
5. Phát AT + RT.
6. Ghi audit `login_succeeded` hoặc `login_failed`.

### 6.2 Refresh bình thường

```
Client -> Identity: POST /auth/refresh (RT gen=0)
Identity -> Redis: Lua check family + MAC + gen
Redis -> Identity: hợp lệ
Identity -> Redis: gen=1, update lastSeen
Identity -> Client: AT1 + RT1
```

- RT0 không dùng lại được.
- RT1 là generation 1.
- AT1 có `sid` = familyId.

### 6.3 Replay RT cũ

```
Client -> Identity: POST /auth/refresh (RT0, gen=0)
Identity -> Redis: family đang gen=1
Redis -> Identity: gen cũ
Identity -> Redis: revoke family
Identity -> Client: 401
Identity -> Audit: token_reuse_detected
```

- Kẻ tấn công có RT0 không lấy được AT mới.
- AT hiện tại của user vẫn dùng được đến khi hết hạn.
- User phải login lại khi AT hết hạn.
- Nếu muốn logout ngay, cần denylist `sid` (xem 10.2).

### 6.4 Refresh song song

Hai tab cùng gửi RT0:

- Request 1 thắng, tạo gen=1.
- Request 2 đến trong grace window: trả lại RT1/AT1 thay vì revoke.
- Request 2 đến sau grace window: bị coi là replay, revoke family.

Grace window là đánh đổi giữa an toàn và trải nghiệm. Cần cấu hình được.

### 6.5 Đổi quyền

```
Admin -> Identity: PUT /admin/roles/{id}/permissions
Identity -> Postgres: update join table + pver++ + outbox (1 transaction)
Identity -> Resource: event permissions.changed
Resource -> Cache: invalidate permission cache
```

- Không publish event trước khi commit.
- Resource service có thể thấy quyền mới trong vài giây, hoặc chậm nhất bằng TTL cache.
- Nếu cần tức thời, dùng introspection/PDP.

### 6.6 Logout / revoke

- Logout: revoke family hiện tại.
- Revoke all: duyệt tất cả family của user.
- Disable user: revoke all + chặn login/refresh.
- Đổi password: revoke all trừ session hiện tại (tùy chọn).

---

## 7. Mô hình dữ liệu khái niệm

### 7.1 ERD

```
User 1---N UserRole N---1 Role 1---N RolePermission N---1 Permission
User 1---N AuditLog
Service 1---N Permission
User 1---N SessionFamily (Redis, không phải Postgres)
Tenant 1---N User/Role (nếu multi-tenant)
```

### 7.2 Thực thể

| Thực thể | Trường chính | Ghi chú |
|---|---|---|
| User | id, email, username, password_hash, status, pver, created_at | Email unique; status active/disabled |
| Role | id, tenant_id?, code, name, is_system | Code bất biến |
| Permission | id, service_id, resource, action, code, description, is_system | Code unique |
| Service | id, name, description, api_key_hash? | Đăng ký catalog |
| RolePermission | role_id, permission_id | Unique cặp |
| UserRole | user_id, role_id | Unique cặp |
| UserPermission | user_id, permission_id, granted_by | Direct grant, optional |
| AuditLog | id, event_type, actor_id, target_id, metadata, created_at | Append-only |
| Outbox | id, event_type, payload, status, created_at | Phát event sau commit |
| SessionFamily | Redis hash | userId, status, gen, absExp, lastSeen, pver |

### 7.3 Ghi chú dữ liệu

- Không lưu permission dưới dạng JSON array trong user/role; khó truy vấn và dễ lost update.
- Dùng bảng join + unique constraint.
- `pver` tăng trong cùng transaction với thay đổi quyền.
- Audit log nên ghi cả `before`/`after` cho thay đổi quyền.
- SessionFamily nằm ở Redis, không cần bảng Postgres; nếu cần audit dài hạn thì ghi event.

---

## 8. Hợp đồng tích hợp microservice

### 8.1 Endpoint chuẩn

| Endpoint | Mục đích | Ghi chú |
|---|---|---|
| `GET /.well-known/openid-configuration` | Discovery | Chuẩn OIDC |
| `GET /.well-known/jwks.json` | Public key | Resource service cache |
| `POST /connect/token` | Login/refresh/client credentials | Chuẩn OAuth2 |
| `POST /connect/revoke` | Revoke RT | Chuẩn RFC 7009 |
| `POST /connect/introspect` | Kiểm tra token | Optional |
| `GET /connect/userinfo` | Thông tin user | Optional |
| `/admin/*` | Quản trị | Bảo vệ bằng permission |

Tên path có thể đổi nếu dùng OpenIddict; điều quan trọng là tuân thủ chuẩn.

### 8.2 Claims trong AT

| Claim | Ý nghĩa | Bắt buộc |
|---|---|---|
| `iss` | Issuer | Có |
| `aud` | Audience (service nhận token) | Có |
| `sub` | User id | Có |
| `sid` | Family/session id | Có |
| `jti` | Token id | Có |
| `iat`, `exp`, `nbf` | Thời gian | Có |
| `scope` | Quyền của client | Có |
| `roles` | Role names/ids | Nên có |
| `pver` | Phiên bản quyền | Nên có |
| `tid` | Tenant id | Nếu multi-tenant |

Không nhét toàn bộ permission vào AT nếu số lượng lớn. Token càng to, header càng dễ vượt giới hạn.

### 8.3 Resource service phải làm gì

1. Lấy discovery/JWKS, cache public key.
2. Validate chữ ký, `iss`, `aud`, `exp`, `nbf`.
3. Kiểm tra permission bằng policy/SDK.
4. Không truy vấn DB/Redis của Identity.
5. Trả 401 nếu token sai/hết hạn; 403 nếu thiếu quyền.
6. Chịu được key rotation: khi gặp `kid` lạ, refresh JWKS một lần.

### 8.4 SDK đề xuất

Một package `Identity.Authorization` cho .NET:

- Cấu hình `Authority`, `Audience`.
- Tự fetch JWKS/cache.
- `[HasPermission("orders:read")]` hoặc policy provider.
- Cache effective permissions theo `(userId, pver)`.
- Không bắt buộc; service ngôn ngữ khác vẫn dùng chuẩn.

---

## 9. Yêu cầu phi chức năng

| Nhóm | Yêu cầu | Mức | Ghi chú |
|---|---|---|---|
| Bảo mật | TLS, HSTS, không log token/password | Must | |
| Bảo mật | Password hash bằng PBKDF2/Argon2id, không tự viết crypto | Must | |
| Bảo mật | CSRF cho refresh cookie; CORS theo client | Must | Nếu dùng cookie |
| Bảo mật | Key rotation, private key trong KMS/secret store | Must | Không để trong appsettings |
| Hiệu năng | Login/refresh p95 < 150ms (nội bộ) | `[ĐỀ XUẤT]` | Cần chốt với tải thật |
| Hiệu năng | Rate limit decision p95 < 5ms | `[ĐỀ XUẤT]` | Redis cùng region |
| Hiệu năng | Validate AT cache < 1ms | `[ĐỀ XUẤT]` | Resource service |
| Sẵn sàng | 99.9% | `[ĐỀ XUẤT]` | Cần chốt |
| Sẵn sàng | Redis/Postgres HA; fail mode rõ | Must | |
| Mở rộng | Identity stateless, scale ngang | Must | State ở Redis/Postgres |
| Mở rộng | Redis Cluster: key cùng hash slot khi dùng Lua nhiều key | Must | |
| Quan sát | Structured log, metrics, tracing | Must | |
| Quan sát | Alert khi replay tăng, 429 tăng, Redis lỗi | Should | |
| Tuân thủ | Audit retention, PII, GDPR | `[CHƯA CHỐT]` | Xem Q-12 |
| Bảo trì | Test concurrency cho Lua; integration test Redis/Postgres | Must | |

---

## 10. Quyết định đề xuất

### 10.1 Bảng quyết định

| ID | Quyết định | Lý do | Thay thế | Trạng thái |
|---|---|---|---|---|
| D-01 | Identity là OIDC provider; resource service dùng JWKS | Tích hợp mọi ngôn ngữ, không chia sẻ secret | Copy symmetric key | `[ĐỀ XUẤT]` |
| D-02 | RT family dùng generation + MAC, state ở Redis | O(1), phát hiện replay, không lưu mọi RT cũ | Lưu hash từng RT + tombstone | `[ĐỀ XUẤT]` |
| D-03 | Rate limit bằng GCRA/token bucket trong Lua | Atomic, nhất quán, ít bộ nhớ | Fixed window, sliding log | `[ĐỀ XUẤT]` |
| D-04 | Ghi DB dùng optimistic/pessimistic row lock; Redis dùng Lua | Đúng công cụ cho từng loại | Redlock cho mọi thứ | `[ĐỀ XUẤT]` |
| D-05 | RBAC catalog + hybrid enforcement | Cân bằng hiệu năng và cập nhật | Chỉ claims, chỉ introspection | `[ĐỀ XUẤT]` |
| D-06 | Tách Redis auth và Redis cache | Tránh evict RT; policy khác nhau | Một Redis cho tất cả | `[ĐỀ XUẤT]` |
| D-07 | Dùng OpenIddict hay tự viết token endpoint | Giảm rủi ro protocol | Tự viết | `[CHƯA CHỐT]` |
| D-08 | Multi-tenant từ đầu hay không | Ảnh hưởng schema/token | Thêm sau | `[CHƯA CHỐT]` |
| D-09 | Admin UI trong scope hay chỉ API | Ảnh hưởng effort | API-first | `[CHƯA CHỐT]` |

### 10.2 Revoke AT tức thời

Mặc định: không. AT sống đến hết TTL. Nếu cần tức thời:

- Denylist `sid` trong Redis, TTL bằng AT TTL.
- Resource service kiểm tra denylist mỗi request (có cache ngắn).
- Chỉ bật cho endpoint nhạy cảm để giảm chi phí.

### 10.3 Vì sao không dùng Redlock cho mọi thứ

- RT/rate limit đã atomic bằng Lua, không cần lock.
- Ghi DB nên dùng row lock/optimistic concurrency.
- Redlock có tranh cãi khi network partition; không nên là nguồn đúng duy nhất cho authorization.
- Nếu buộc phải dùng distributed lock: `SET NX PX`, fencing token, transaction ngắn.

---

## 11. Câu hỏi mở

Các câu này chưa cần trả lời ngay. Khi trả lời, chỉ cần ghi mã.

| ID | Câu hỏi | Lựa chọn | Ảnh hưởng | Đề xuất |
|---|---|---|---|---|
| Q-01 | Client chính là gì? | SPA / MVC / mobile / M2M | RT cookie hay body; PKCE/BFF; CSRF | Cần biết trước khi làm auth |
| Q-02 | Có multi-tenant không? | Có / không | `tid`, schema, role scope | Nếu có, làm từ đầu |
| Q-03 | Quyền thay đổi cần hiệu lực bao lâu? | Tức thời / ≤ AT TTL | Claims vs hybrid vs introspection | Hybrid |
| Q-04 | Có cần revoke AT tức thời? | Có / không | Denylist, chi phí mỗi request | Không, trừ endpoint nhạy cảm |
| Q-05 | Quy mô user/RPS? Redis cluster? | Số liệu | Key design, HA, sharding | Cần số liệu |
| Q-06 | Dùng OpenIddict hay tự viết? Có login Google/Entra? | OpenIddict / custom / external IdP | Effort, bảo mật | Spike OpenIddict |
| Q-07 | User store và MFA? | ASP.NET Identity / custom; MFA phase 1? | Schema, package, UX | Identity + MFA phase 2 |
| Q-08 | Admin UI có trong scope? | API only / có UI | Effort, frontend | API-first |
| Q-09 | CAP/RabbitMQ/Hangfire dùng thật? | Dùng / bỏ | Outbox, cleanup, dependency | Dùng CAP cho outbox nếu cần |
| Q-10 | Có tự đăng ký tài khoản? | Có / không | Email verify, abuse | Không ở phase 1 |
| Q-11 | Email provider nào? | SMTP / SES / khác | Reset password, verify | Cần chốt |
| Q-12 | Audit retention/compliance? | 90 ngày / 1 năm / khác | Storage, PII | Cần chốt |
| Q-13 | RT giao cho client thế nào? | Cookie / body / cả hai | Bảo mật, CSRF, mobile | Cookie cho web, body cho native |
| Q-14 | Có ràng buộc RT với thiết bị? | Có / không | Chống trộm token, UX | Cân nhắc phase 2 |

**Năm câu quan trọng nhất:** Q-01, Q-02, Q-03, Q-06, Q-07.

---

## 12. Lộ trình dự kiến

| Phase | Nội dung | Điều kiện ra |
|---|---|---|
| 0. Chốt quyết định | Trả lời Q-01..Q-07; chọn OpenIddict/custom | BRD 0.2 + ADR |
| 1. MVP | Login, AT/RT family, JWKS, logout, rate limit login, RBAC cơ bản, audit | AC-01..AC-06 |
| 2. Hoàn thiện | MFA, session management, admin UI/API đầy đủ, key rotation, SDK, introspection | Demo tích hợp 2 service |
| 3. Mở rộng | Multi-tenant, external IdP, ABAC, SCIM, compliance | Theo nhu cầu |

Không nên làm hết trong một phase. MVP phải chạy được end-to-end trước khi thêm ABAC/UI.

---

## 13. Tiêu chí nghiệm thu

- [ ] **AC-01:** Service B validate được AT của Identity bằng JWKS, không copy secret.
- [ ] **AC-02:** Login trả AT + RT; RT dùng một lần.
- [ ] **AC-03:** Replay RT cũ revoke family; refresh tiếp theo trả 401.
- [ ] **AC-04:** Hai refresh song song trong grace window không revoke oan; ngoài window thì revoke.
- [ ] **AC-05:** Rate limit dùng chung giữa 2 instance; trả 429 + `Retry-After`.
- [ ] **AC-06:** Admin tạo permission/role, gán cho user; resource service enforce đúng.
- [ ] **AC-07:** Thay đổi quyền có hiệu lực trong mục tiêu đã chốt (tức thời hoặc ≤ TTL).
- [ ] **AC-08:** Audit có đủ login, replay, thay đổi quyền.
- [ ] **AC-09:** Không có secret trong `appsettings.json`; thiếu config thì startup fail.
- [ ] **AC-10:** Có test concurrency cho Lua và test tích hợp Redis/Postgres.
- [ ] **AC-11:** `dotnet build` 0 warning; `dotnet test` xanh.

---

## 14. Rủi ro

| Rủi ro | Ảnh hưởng | Giảm thiểu |
|---|---|---|
| Tự viết OAuth2/OIDC sai | Lỗ hổng bảo mật | Dùng OpenIddict hoặc security review |
| Redis mất dữ liệu / evict RT | User logout hàng loạt | `noeviction`, AOF, replica, tách Redis |
| False positive replay | User bị logout oan | Grace window, client single-flight |
| Token quá to | 431/header limit | Hybrid, không nhét toàn bộ permission |
| Permission bùng nổ | Khó quản trị | Catalog, namespace, role |
| Multi-tenant thêm sau | Phải sửa schema/token | Chốt Q-02 sớm |
| Scope creep | MVP không xong | Phase rõ ràng, API-first |
| CAP/Hangfire không dùng | Tăng dependency | Quyết định Q-09 |
| Clock skew | Token bị từ chối | ClockSkew 30s, NTP |
| Admin UI quá lớn | Chậm tiến độ | API-first, UI sau |

---

## 15. Thuật ngữ

| Thuật ngữ | Giải thích |
|---|---|
| AT | Access token, JWT ngắn hạn |
| RT | Refresh token, token dài hạn để lấy AT mới |
| Family | Chuỗi RT của một lần login trên một thiết bị |
| Generation | Số thứ tự của RT trong family |
| JWKS | JSON Web Key Set, bộ public key để validate JWT |
| OIDC | OpenID Connect, lớp chuẩn hóa trên OAuth2 |
| PKCE | Cơ chế bảo vệ authorization code cho client public |
| RBAC | Role-based access control |
| ABAC | Attribute-based access control |
| PDP | Policy decision point, nơi quyết định quyền |
| PEP | Policy enforcement point, nơi kiểm tra quyền |
| GCRA | Thuật toán rate limit dựa trên khoảng cách thời gian |
| `pver` | Phiên bản quyền của user |
| M2M | Machine-to-machine |
| BFF | Backend for frontend |
| CSRF | Cross-site request forgery |
| XSS | Cross-site scripting |

---

## Phụ lục A — Redis key schema

```
auth:{familyId}                 HASH    userId, status, gen, absExp, lastSeen, pver, clientId
auth:user:{userId}:families     SET     familyId...
rl:{policy}:{subject}           STRING  GCRA state / counter / token bucket
lock:{resource}                 STRING  owner + fencing token (nếu dùng)
```

Ghi chú:

- `{familyId}` là hash tag để mọi key của family cùng slot khi Redis Cluster.
- `auth:{familyId}` TTL = absolute expiry.
- `auth:user:{userId}:families` dùng để revoke all.
- Rate limit key TTL = cửa sổ reset.
- Không dùng `IDistributedCache` cho các lệnh Lua/hash/set; dùng `IConnectionMultiplexer`.

---

## Phụ lục B — JWT claims

| Claim | Ví dụ | Ghi chú |
|---|---|---|
| `iss` | `https://identity.example.com` | Phải khớp discovery |
| `aud` | `orders-api` | Mỗi service một audience hoặc scope |
| `sub` | `user-123` | User id |
| `sid` | `family-abc` | Family id |
| `jti` | `token-xyz` | Duy nhất |
| `iat` | `1760000000` | Issued at |
| `exp` | `1760000300` | Hết hạn |
| `nbf` | `1760000000` | Not before |
| `scope` | `orders.read orders.write` | Quyền của client |
| `roles` | `order-manager` | Role names/ids |
| `pver` | `42` | Phiên bản quyền |
| `tid` | `tenant-1` | Nếu multi-tenant |

---

## Phụ lục C — Quy ước permission

Định dạng:

```
{service}:{resource}:{action}
```

Ví dụ:

```
orders:order:read
orders:order:refund
identity:user:manage
identity:role:manage
```

Quy tắc:

- Chữ thường, không dấu cách.
- `service` là namespace của service sở hữu.
- `resource` là đối tượng nghiệp vụ.
- `action` là hành động.
- Code bất biến sau khi tạo; đổi tên hiển thị được.
- Không dùng wildcard ở phiên bản đầu; nếu cần, định nghĩa rõ.

---

## Phụ lục D — Mã lỗi

| Mã | HTTP | Khi nào |
|---|---|---|
| `invalid_request` | 400 | Thiếu/sai tham số |
| `invalid_client` | 401 | Client sai |
| `invalid_grant` | 400 | RT sai/hết hạn |
| `unauthorized_client` | 400 | Client không được dùng grant |
| `unsupported_grant_type` | 400 | Grant không hỗ trợ |
| `invalid_scope` | 400 | Scope sai |
| `access_denied` | 403 | User/role không đủ quyền |
| `token_reuse_detected` | 401 | RT cũ bị replay |
| `session_revoked` | 401 | Family đã bị revoke |
| `rate_limited` | 429 | Vượt rate limit |
| `temporarily_unavailable` | 503 | Redis/DB không sẵn sàng |

Admin API dùng ProblemDetails (`application/problem+json`) theo quy ước hiện có.

---

## Phụ lục E — Gợi ý cho session sau

Thứ tự nên chốt:

1. **Q-01** client types — quyết định cookie/BFF/PKCE.
2. **Q-02** multi-tenant — quyết định schema/token.
3. **Q-03** độ trễ cập nhật quyền — quyết định claims/hybrid/introspection.
4. **Q-06** OpenIddict hay custom — quyết định effort và rủi ro.
5. **Q-07** user store/MFA — quyết định package và schema.

Sau khi chốt 5 câu này, cập nhật BRD lên 0.2 và tạo ADR cho từng quyết định lớn.

Khi muốn hỏi lại, chỉ cần nói ví dụ:

```
Giải thích lại BR-TOKEN-06 và Q-03, chưa hiểu grace window.
```

---

*Hết bản nháp 0.1.*
