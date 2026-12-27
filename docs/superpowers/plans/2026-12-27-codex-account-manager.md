# Codex Manager Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** App desktop Windows chạy Codex bên trong, tự chuyển tài khoản khi hết quota và mở lại phiên đang dở; kèm bản web quản lý tài khoản và lệnh `cxm`.

**Architecture:** `Cxm.Core` giữ toàn bộ logic (tài khoản, quota, chuyển, theo dõi phiên, điều phối). Desktop và CLI chỉ khác nhau ở cách chạy tiến trình Codex (`ICodexHost`). Desktop và web dùng chung phần giao diện tài khoản trong `Cxm.UI`.

**Tech Stack:** C#/.NET 10, .NET MAUI Blazor Hybrid (Windows), Blazor Web, ConPTY qua P/Invoke, xterm.js, xUnit, bUnit, Inno Setup.

**Spec:** `docs/superpowers/specs/2026-12-27-codex-account-manager-design.md`

## Global Constraints

- Windows 11 x64. Codex CLI đã kiểm tra: 0.180.0. Chỉ tài khoản đăng nhập bằng ChatGPT.
- TFM: thư viện, CLI, web và test dùng `net10.0-windows10.0.19041.0`; MAUI chỉ có TFM này, không Android/iOS/macOS.
- Dữ liệu ở `~/.cxm`; Codex làm việc ở `CODEX_HOME` nếu có đặt, nếu không thì `~/.codex`. Khi chuyển chỉ được thay `auth.json`.
- Không in, log, đưa vào exception hoặc gửi xuống trình duyệt: `access_token`, `refresh_token`, `id_token`.
- Không tự gửi lại câu lệnh. Không đóng tiến trình tool không mở. Không gọi `account/rateLimitResetCredit/consume`.
- Không sửa file phiên của Codex, kể cả các trường ghi tài khoản tạo phiên.
- Test tự động chỉ dùng thư mục tạm và FakeCodex; không đọc hay ghi `~/.codex`, `~/.cxm` thật.
- Chữ trên giao diện bằng tiếng Việt. Mã nguồn bằng tiếng Anh.
- Tên tài khoản khớp `^[A-Za-z0-9_-]{1,32}$` và không phải `add`, `list`, `use`, `remove`, `web`, `help` (không phân biệt hoa thường).

## Review Focus

1. **Làm mới quota của một tài khoản đúng lúc chuyển sang nó:** token mới không được mất. Test ở Task 6.
2. **Người dùng tự `codex login` bên ngoài tool:** đăng nhập đó không bị ghi đè. Test ở Task 6.
3. **Đường dẫn có dấu cách và tiếng Việt**, ví dụ `D:\Dự án\web bán hàng`: Codex mở đúng thư mục. Test ở Task 8.
4. **Đọc file phiên khi Codex mới ghi được nửa dòng:** đợi đủ dòng, không lỗi, không bỏ sót. Test ở Task 7.
5. **Mở app hai lần, hoặc app và `cxm` cùng lúc:** không chuyển chồng lên nhau. Test ở Task 3 và Task 9.

## File Structure

```
CodexManager.slnx
src/Cxm.Core/
  Storage/    CxmPaths.cs  AtomicFile.cs  CxmLock.cs  StateStore.cs  AccountStore.cs  AuthIdentity.cs
  Codex/      CodexLocator.cs  CodexLogin.cs  AppServerClient.cs  CodexProcesses.cs
  Quota/      QuotaModels.cs  QuotaParser.cs  QuotaService.cs
  Switching/  AccountSelector.cs  AccountSwitcher.cs
  Sessions/   SessionWatcher.cs  SessionRunner.cs  ICodexHost.cs  ResumeArguments.cs
  Terminal/   ConPtyHost.cs  NativeMethods.cs
  AccountManager.cs         mặt trước duy nhất cho mọi giao diện
src/Cxm.UI/                 AccountsPanel, AddAccountDialog, QuotaBar
src/Cxm.Desktop/            MAUI: MainPage, Workspace, TerminalPane, FirstRun
src/Cxm.Web/                WebHost, OneTimeAccess
src/Cxm.Cli/                Program, ConsoleHost
tests/Cxm.Tests/            tests/FakeCodex/
installer/                  CodexManager.iss  build.ps1
docs/spikes/                kết quả thử nghiệm
```

---

## Giai đoạn A: thử nghiệm

### Task 1: Thử với hai tài khoản thật (cổng quyết định)

Làm trước khi cài .NET. Dùng một `CODEX_HOME` tạm và đăng nhập mới, nên không đụng tới `~/.codex`.

**Files:**
- Create: `docs/spikes/2026-12-codex-behaviour.md`

- [ ] **Step 1: Khởi tạo git**

Chạy `git init -b main`, tạo `.gitignore` gồm `bin/`, `obj/`, `artifacts/`, `*.user`, `.spike/`, rồi commit `.gitignore` và `docs/`. Tạo nhánh `feat/codex-manager`.

- [ ] **Step 2: Đăng nhập hai tài khoản**

Tạo `.spike/home`, `.spike/a`, `.spike/b`. Trong `a` và `b` ghi `config.toml` có `cli_auth_credentials_store = "file"`. Người dùng tự đăng nhập:

```powershell
$env:CODEX_HOME = "$PWD\.spike\a"; codex login
$env:CODEX_HOME = "$PWD\.spike\b"; codex login
```

Kỳ vọng: mỗi thư mục có `auth.json` riêng. Không in nội dung file.

- [ ] **Step 3: Mở lại phiên bằng tài khoản khác**

Chép `a/auth.json` vào `.spike/home`, đặt `CODEX_HOME` tới đó, mở `codex` và yêu cầu nhớ từ `CAM-42`. Thoát. Thay bằng `b/auth.json`, chạy `codex resume <id>` và hỏi từ đã nhớ.

Đạt khi Codex trả lời `CAM-42` bằng tài khoản B. Ghi lại `account_scoped` là true hay false, và lỗi nếu có. Thử thêm chiều B sang A.

- [ ] **Step 4: Đóng đột ngột**

Đóng tiến trình khi Codex đang chờ nhập, rồi `codex resume <id>`. Đạt khi lịch sử còn nguyên.

- [ ] **Step 5: Tiến trình Codex khác**

Liệt kê các tiến trình `codex.exe` cùng tiến trình cha và loại (TUI, `app-server`, dịch vụ nền). Mở một `app-server` trên `.spike/home` khi đang là tài khoản A, đổi file sang B, rồi gọi `account/read`. Ghi lại nó báo tài khoản nào, và có ghi `auth.json` của A đè lên B không.

Lặp lại Step 3 khi mở Codex có và không có `--no-daemon`. Nếu dịch vụ nền giữ đăng nhập cũ, tool luôn mở Codex với `--no-daemon`; ghi quyết định này vào file spike để Task 8 và 9 dùng.

- [ ] **Step 6: Dấu hiệu hết quota**

Khi một tài khoản hết quota, lưu các dòng cuối của file phiên và kết quả `account/rateLimits/read`. Thay mã tài khoản, email, nội dung hội thoại bằng giá trị giả. Nếu chưa tài khoản nào hết quota, ghi "chưa quan sát"; Task 5 dùng dữ liệu dựng theo schema và bước này phải xong trước Task 14.

- [ ] **Step 7: Quyết định**

| Kết quả | Việc tiếp theo |
|---|---|
| Step 3 và 4 đạt | Làm tiếp Task 2 |
| Step 3 không đạt | **Dừng, báo người dùng.** Sửa spec và Task 9 theo hướng mở phiên mới kèm bản tóm tắt |
| Tiến trình khác không ghi đè đăng nhập | Task 6 chỉ chặn với loại tiến trình có rủi ro |
| Tiến trình khác ghi đè đăng nhập | Task 6 chặn với mọi tiến trình dùng chung `CODEX_HOME` |

Ghi kết quả vào `docs/spikes/2026-12-codex-behaviour.md`, xóa `.spike/` sau khi người dùng đồng ý, commit `docs: record codex behaviour spike`.

### Task 2: Khung dự án và Codex chạy trong MAUI

**Files:**
- Create: `CodexManager.slnx`, `Directory.Build.props`, các project trong File Structure
- Create: `src/Cxm.Core/Sessions/ICodexHost.cs`, `src/Cxm.Core/Terminal/ConPtyHost.cs`, `src/Cxm.Core/Terminal/NativeMethods.cs`
- Create: `src/Cxm.Desktop/Components/TerminalPane.razor`, `src/Cxm.Desktop/wwwroot/js/terminal.js`, `src/Cxm.Desktop/wwwroot/lib/xterm/`
- Test: `tests/Cxm.Tests/Terminal/ConPtyHostTests.cs`

**Interfaces:**
- Produces:

```csharp
public sealed record CodexLaunch(string Executable, IReadOnlyList<string> Arguments,
    string WorkingDirectory, IReadOnlyDictionary<string, string>? Environment = null);

public interface ICodexHost : IAsyncDisposable
{
    int? ProcessId { get; }
    Task StartAsync(CodexLaunch launch, CancellationToken ct);
    Task<int> WaitForExitAsync(CancellationToken ct);
    Task StopAsync(CancellationToken ct);   // chỉ cây tiến trình do host này mở
}

public sealed class ConPtyHost(int columns, int rows) : ICodexHost
{
    public event Action<ReadOnlyMemory<byte>>? Output;
    public ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct);
    public void Resize(int columns, int rows);
}
```

- [ ] **Step 1: Cài công cụ** (người dùng đồng ý trước khi cài)

```powershell
winget install Microsoft.DotNet.SDK.10
dotnet workload install maui-windows
```

Kỳ vọng: `dotnet --list-sdks` có `10.0.x`, `dotnet workload list` có `maui-windows`.

- [ ] **Step 2: Tạo solution**

Dùng template `maui-blazor`, `razorclasslib`, `blazor`, `console`, `classlib`, `xunit`. `Directory.Build.props` bật `Nullable`, `ImplicitUsings`, `TreatWarningsAsErrors`. Desktop đặt `WindowsPackageType=None`. `dotnet build` phải thành công.

- [ ] **Step 3: Viết test ConPTY, chạy và thấy thất bại**

```csharp
[Fact] public async Task Output_from_child_is_received()      // cmd /c echo xin-chao → Output chứa "xin-chao"
[Fact] public async Task Input_reaches_child()                // cmd, ghi "echo a^b\r" → Output chứa "ab"
[Fact] public async Task Stop_kills_child_and_grandchild()    // cmd mở ping -t; sau StopAsync cả hai PID đã thoát
[Fact] public async Task Stop_leaves_unrelated_process_alive()
```

- [ ] **Step 4: Viết `ConPtyHost`**

Dùng `CreatePseudoConsole` và Job Object với `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`. Tiến trình được tạo ở trạng thái treo, gán vào job, rồi mới chạy. Tham số được đóng dấu ngoặc theo quy tắc `CommandLineToArgvW`. Chạy lại test: PASS.

- [ ] **Step 5: Nối với xterm.js**

`terminal.js` xuất `create(element, dotNetRef)`, `write(id, base64)`, `fit(id)`, `dispose(id)`. Dữ liệu qua lại bằng base64 để không cắt ký tự UTF-8. Gộp output mỗi 16 ms. `Ctrl+C` sao chép khi có vùng chọn, nếu không thì gửi xuống Codex; `Ctrl+V` dán. xterm.js nằm trong app, không dùng CDN.

- [ ] **Step 6: Kiểm tra tay với Codex thật và ghi vào file spike**

Phải đạt: màu và khung vẽ đúng, phím mũi tên, `Esc`, `Shift+Enter`, dán nhiều dòng, đổi kích thước, cuộn, gõ `tiếng Việt có dấu` bằng Unikey. Nếu gõ tiếng Việt hoặc hiển thị không sửa được, dừng và báo người dùng.

- [ ] **Step 7: Commit** `feat: scaffold solution and host codex in MAUI`

---

## Giai đoạn B: lõi

### Task 3: Lưu trữ và khóa

**Files:**
- Create: `src/Cxm.Core/Storage/*.cs`
- Test: `tests/Cxm.Tests/Storage/{AuthIdentity,StateStore,CxmLock,AccountStore}Tests.cs`

**Interfaces:**
- Produces:

```csharp
public sealed record CxmPaths(string CxmHome, string CodexHome)
{   // StateFile, LocksDirectory, CodexAuth, CodexSessions, AccountHome(name), AccountAuth(name)
    public static CxmPaths FromEnvironment();   // CXM_HOME và CODEX_HOME được ưu tiên
}
public sealed record AuthIdentity(string AccountId, string UserId, string? Email, string? PlanType)
{
    public bool SameAs(AuthIdentity other);           // so AccountId và UserId
    public static AuthIdentity? TryRead(string authFile);
}
public sealed record CxmState(string? ActiveAccount, IReadOnlyList<string> Accounts,
    IReadOnlyList<string> RecentProjects, bool RiskAccepted);
public sealed class StateStore(CxmPaths paths) { CxmState Load(); void Save(CxmState state); }
public sealed class CxmLock(CxmPaths paths)
{   // "switch" hoặc "account-<name>"
    public Task<IDisposable> AcquireAsync(string name, TimeSpan timeout, CancellationToken ct);
}
public sealed class AccountStore(CxmPaths paths, StateStore state)
{
    static bool IsValidName(string name);
    void Import(string name, string authFile);        // từ chối tên sai, trùng tên, trùng danh tính
    void Remove(string name);                         // từ chối tài khoản đang dùng
    AuthIdentity? Identity(string name);
}
public sealed class CxmException(string userMessage) : Exception(userMessage);
```

- [ ] **Step 1: Viết test, chạy và thấy thất bại**

```csharp
TryRead_reads_account_and_user_from_id_token()
TryRead_returns_null_for_api_key_or_corrupt_file()
Same_workspace_different_users_are_different_identities()  // cùng AccountId, khác UserId
Exception_text_never_contains_token()                      // dùng token "SECRET-REFRESH"
Save_is_atomic_and_leaves_no_temp_file()
Corrupt_state_is_backed_up_and_rebuilt_from_account_folders()
Second_process_waits_then_times_out()
Lock_is_released_when_owner_process_dies()
IsValidName: "acc-1" đúng; "", "a b", "../x", "List", 33 ký tự sai
Import_rejects_duplicate_identity_even_with_new_name()
Remove_rejects_active_account()
```

- [ ] **Step 2: Viết phần thực thi**

- Danh tính lấy từ claim `https://api.openai.com/auth` của `id_token`: `chatgpt_account_id`, `chatgpt_user_id`, `chatgpt_plan_type`; `email` ở cấp ngoài. Chỉ giải mã, không cần xác minh chữ ký.
- `AtomicFile` ghi file tạm cùng thư mục, `Flush(true)`, rồi `File.Move(overwrite: true)`.
- Khóa là file mở bằng `FileShare.None` trong `~/.cxm/locks`, nên Windows tự nhả khi tiến trình chết.
- Tạo `~/.cxm` với ACL không kế thừa, chỉ cấp cho người dùng hiện tại và `SYSTEM`.
- Mỗi thư mục tài khoản có `config.toml` với `cli_auth_credentials_store = "file"`.

- [ ] **Step 3: Chạy `dotnet test --filter Storage`:** PASS
- [ ] **Step 4: Commit** `feat: add account storage, state and locking`

### Task 4: Tìm Codex, đăng nhập và FakeCodex

**Files:**
- Create: `src/Cxm.Core/Codex/{CodexLocator,CodexLogin}.cs`, `tests/FakeCodex/Program.cs`
- Test: `tests/Cxm.Tests/Codex/{CodexLocator,CodexLogin}Tests.cs`

**Interfaces:**
- Consumes: `CxmPaths`, `AccountStore`, `CxmLock`
- Produces:

```csharp
public sealed record CodexInstall(string Executable, string Version);
public sealed class CodexLocator { Task<CodexInstall?> FindAsync(CancellationToken ct); }
public sealed class CodexLogin
{
    Task AddAsync(string name, CancellationToken ct);        // mở trình duyệt đăng nhập
    void AddCurrent(string name);                            // lưu ~/.codex/auth.json và đặt làm tài khoản đang dùng
    Task ReLoginAsync(string name, CancellationToken ct);    // danh tính mới phải trùng danh tính cũ
}
```

- [ ] **Step 1: Viết FakeCodex**

Điều khiển bằng file JSON ở biến `FAKE_CODEX_SCRIPT`. Hỗ trợ `--version`, `login`, `app-server`, `resume <id>` và chế độ tương tác. Nó ghi file phiên đúng dạng Codex, và ghi tham số, thư mục làm việc, danh tính đang dùng vào một file nhật ký để test kiểm tra.

- [ ] **Step 2: Viết test, chạy và thấy thất bại**

```csharp
Finds_native_exe_behind_npm_shim()
Finds_codex_exe_directly_on_path()
Returns_null_when_missing()
Login_runs_in_temporary_home_then_moves_into_place()
Cancelled_or_failed_login_leaves_nothing_behind()
Login_with_already_saved_account_is_rejected()
ReLogin_with_different_identity_is_rejected_and_keeps_old_login()
AddCurrent_rejects_keyring_storage_with_instructions()
```

- [ ] **Step 3: Viết phần thực thi**

Với bản npm, từ `codex.cmd` tìm `node_modules/@openai/codex/node_modules/@openai/codex-win32-x64/vendor/x86_64-pc-windows-msvc/bin/codex.exe`. Tìm lại mỗi lần mở phiên, vì Codex có thể đã cập nhật. Đăng nhập trong `~/.cxm/tmp/<guid>`, chỉ chuyển vào chỗ chính thức sau khi đọc được danh tính.

- [ ] **Step 4: Chạy `dotnet test --filter Codex`:** PASS
- [ ] **Step 5: Commit** `feat: locate codex and add accounts`

### Task 5: Đọc quota

**Files:**
- Create: `src/Cxm.Core/Quota/*.cs`, `src/Cxm.Core/Codex/AppServerClient.cs`
- Test: `tests/Cxm.Tests/Quota/{QuotaParser,QuotaService}Tests.cs`, `tests/Cxm.Tests/Fixtures/quota/*.json`

**Interfaces:**
- Consumes: `CodexLocator`, `CxmPaths`, `CxmLock`, `StateStore`
- Produces:

```csharp
public enum QuotaStatus { Available, Exhausted, NeedsLogin, Unknown }
public sealed record QuotaWindow(int UsedPercent, long? DurationMinutes, DateTimeOffset? ResetsAt);
public sealed record QuotaSnapshot(QuotaStatus Status, string? PlanType,
    QuotaWindow? Primary, QuotaWindow? Secondary, DateTimeOffset? AvailableAt, DateTimeOffset FetchedAt);
public static class QuotaParser { static QuotaSnapshot Parse(JsonElement result, DateTimeOffset now); }
public interface IQuotaService { Task<QuotaSnapshot> ReadAsync(string account, CancellationToken ct); }
```

- [ ] **Step 1: Viết test theo bảng, chạy và thấy thất bại**

Dùng `rateLimitsByLimitId["codex"]` nếu có, nếu không thì `rateLimits`. Xét từ trên xuống:

| Điều kiện | Kết quả |
|---|---|
| `spendControlReached` là true | Exhausted |
| `rateLimitReachedType` khác null và khác `rate_limit_reached` | Exhausted |
| `credits.hasCredits` hoặc `credits.unlimited` | Available |
| `rateLimitReachedType` là `rate_limit_reached` | Exhausted |
| `ordinaryUsageAllowed` là false / true | Exhausted / Available |
| Có khung thời gian ≥ 100%, `credits` có dữ liệu và không còn credit | Exhausted |
| Có khung thời gian ≥ 100%, `credits` là null | Unknown |
| Còn lại | Available |

`AvailableAt` là giờ hồi muộn nhất trong các khung ≥ 100%; null nếu không biết. Test thêm: giờ hồi đã qua, thiếu `secondary`, `planType` lạ, trường mới không biết.

```csharp
Reads_inactive_account_using_its_own_home()
Reads_active_account_using_codex_home()
Timeout_or_network_error_returns_Unknown()       // 20 giây
Expired_login_returns_NeedsLogin()
App_server_process_is_gone_after_read()
```

- [ ] **Step 2: Viết phần thực thi**

`AppServerClient` nói JSON theo từng dòng qua stdin/stdout của `codex app-server`: gửi `initialize`, thông báo `initialized`, rồi `account/rateLimits/read`. Bỏ qua thông báo không liên quan. Giữ khóa `account-<name>` suốt lúc tiến trình sống, vì nó có thể làm mới token. Nếu Task 1 Step 6 có dữ liệu thật, thêm vào fixtures và sửa bảng cho khớp.

- [ ] **Step 3: Chạy `dotnet test --filter Quota`:** PASS
- [ ] **Step 4: Commit** `feat: read account quota`

### Task 6: Chọn và chuyển tài khoản

**Files:**
- Create: `src/Cxm.Core/Switching/*.cs`, `src/Cxm.Core/Codex/CodexProcesses.cs`
- Test: `tests/Cxm.Tests/Switching/{AccountSelector,AccountSwitcher}Tests.cs`

**Interfaces:**
- Consumes: Task 3, `IQuotaService`
- Produces:

```csharp
public sealed record Selection(string? Account, string? EarliestAccount, DateTimeOffset? EarliestAt);
public sealed class AccountSelector(StateStore state, IQuotaService quota)
{   // bắt đầu sau `current`, quay vòng, không xét lại `current`
    Task<Selection> NextAsync(string? current, CancellationToken ct);
}
public interface ICodexProcesses { int CountOthers(int? ownRootPid); }   // chỉ để báo, không chặn
public enum SwitchResult { Switched, AlreadyActive, UnsavedLogin, NeedsLogin }
public sealed class AccountSwitcher
{
    Task<SwitchResult> SwitchAsync(string target, CancellationToken ct);
    void Recover();   // gọi khi khởi động
}
```

- [ ] **Step 1: Viết test, chạy và thấy thất bại**

```csharp
Next_wraps_around_in_added_order()                    // [a,b,c], đang c → a
Next_skips_exhausted_needs_login_and_unknown()
All_exhausted_returns_earliest_reset()
Switch_saves_refreshed_token_of_old_account()
Switch_changes_only_auth_json_in_codex_home()
Manual_login_outside_tool_returns_UnsavedLogin_and_changes_nothing()
Late_token_refresh_by_old_codex_process_is_reconciled()   // file quay về A sau khi chuyển sang B; không mất token nào
Quota_refresh_during_switch_keeps_newest_token()      // FakeCodex đổi token trong lúc đọc
Crash_after_each_step_then_Recover_loses_no_login()   // chèn lỗi sau từng bước 3, 4, 5 của spec
Missing_codex_auth_restores_from_active_account()
```

- [ ] **Step 2: Viết phần thực thi**

Thứ tự khóa cố định: `switch`, rồi hai khóa tài khoản theo thứ tự chữ cái. Tiến trình Codex khác không chặn (kết quả Task 1); `CountOthers` bỏ qua cây tiến trình của tool. `Recover` tin vào danh tính trong `~/.codex/auth.json`, không tin `state.json`.

- [ ] **Step 3: Chạy `dotnet test --filter Switching`:** PASS
- [ ] **Step 4: Commit** `feat: select and switch accounts safely`

### Task 7: Theo dõi phiên

**Files:**
- Create: `src/Cxm.Core/Sessions/SessionWatcher.cs`
- Test: `tests/Cxm.Tests/Sessions/SessionWatcherTests.cs`

**Interfaces:**
- Produces:

```csharp
public sealed class SessionWatcher : IAsyncDisposable
{
    public SessionWatcher(string sessionsDirectory, string workingDirectory,
        DateTimeOffset startedAt, string? knownSessionId);
    public string? SessionId { get; }       // null khi chưa biết hoặc có nhiều ứng viên
    public bool TurnRunning { get; }
    public string? Model { get; }           // model của lượt gần nhất
    public event Action? LimitSuspected;
    public event Action? TurnEnded;
    public Task StartAsync(CancellationToken ct);
}
```

- [ ] **Step 1: Viết test, chạy và thấy thất bại**

```csharp
Identifies_new_session_by_cwd_and_start_time()        // so đường dẫn không phân biệt hoa thường
Two_matching_sessions_leave_SessionId_null()
Partial_line_is_processed_once_when_completed()
Broken_or_unknown_lines_are_ignored()
Usage_limit_error_in_task_complete_raises_LimitSuspected()   // fixture thật usage-limit-turn.jsonl
Reached_type_or_100_percent_raises_LimitSuspected_once_per_turn()
task_started_and_task_complete_track_TurnRunning()
Resumed_session_ignores_events_written_before_start()
Session_file_can_be_read_while_codex_writes_it()
```

- [ ] **Step 2: Viết phần thực thi**

Kiểm tra file mỗi 500 ms, mở bằng `FileShare.ReadWrite | FileShare.Delete`, nhớ vị trí byte. Mã phiên là `session_meta.payload.id`, thư mục là `payload.cwd`. Dấu hiệu chính là `task_complete.payload.error.codex_error_info` bằng `usage_limit_exceeded`; dấu hiệu phụ ở `event_msg/token_count`, trường `payload.rate_limits`. Lượt kết thúc ở `task_complete`, `turn_aborted`, và dấu hiệu khác nếu Task 1 Step 6 ghi nhận. Chỉ đọc các trường này; không lưu nội dung hội thoại.

- [ ] **Step 3: Chạy `dotnet test --filter SessionWatcher`:** PASS
- [ ] **Step 4: Commit** `feat: watch codex sessions`

### Task 8: Tham số mở lại phiên

**Files:**
- Create: `src/Cxm.Core/Sessions/ResumeArguments.cs`
- Test: `tests/Cxm.Tests/Sessions/ResumeArgumentsTests.cs`, bổ sung `tests/Cxm.Tests/Terminal/ConPtyHostTests.cs`

**Interfaces:**
- Produces: `static IReadOnlyList<string>? ResumeArguments.Build(IReadOnlyList<string> original, string? sessionId)`; null nghĩa là không thể mở lại tự động một cách an toàn.

- [ ] **Step 1: Viết test, chạy và thấy thất bại**

| Ban đầu | Mã phiên | Kết quả |
|---|---|---|
| (trống) | `id1` | `resume id1` |
| `-m gpt-x "sửa lỗi"` | `id1` | `resume id1 -m gpt-x` |
| `-s read-only --search` | `id1` | `resume id1 -s read-only --search` |
| `resume id0 -p work` | `id1` | `resume id1 -p work` |
| (trống) | null | null |
| `--co-moi-la x` | `id1` | null |

Thêm test ConPTY: FakeCodex mở ở `<tạm>\Dự án\web bán hàng` nhận đúng thư mục và đúng tham số `câu có "ngoặc" và \`.

- [ ] **Step 2: Viết phần thực thi**

Danh sách tùy chọn lấy từ `codex resume --help` của 0.180.0, tách loại có giá trị và không giá trị. Bỏ `--last`, `--all`, `-i/--image` vì chúng chỉ thuộc lần mở đầu. Mọi lần mở Codex tương tác đều có `--no-daemon`, do `SessionRunner` thêm vào; `ResumeArguments` bỏ bản trùng. Gặp tùy chọn lạ thì trả null, để không âm thầm bỏ một thiết lập an toàn như sandbox.

- [ ] **Step 3: Chạy `dotnet test --filter "ResumeArguments|ConPty"`:** PASS
- [ ] **Step 4: Commit** `feat: build safe resume arguments`

### Task 9: Điều phối tự chuyển

**Files:**
- Create: `src/Cxm.Core/Sessions/SessionRunner.cs`, `src/Cxm.Core/AccountManager.cs`
- Test: `tests/Cxm.Tests/Sessions/SessionRunnerTests.cs`, `tests/Cxm.Tests/AccountManagerTests.cs`

**Interfaces:**
- Consumes: Task 2 đến Task 8
- Produces:

```csharp
public abstract record RunnerNotice
{
    public sealed record Switched(string From, string To, string? ReplacedModel, string? NewModel, int OtherCodexCount) : RunnerNotice;
    public sealed record AllExhausted(string? Account, DateTimeOffset? At) : RunnerNotice;
    public sealed record Blocked(SwitchResult Reason) : RunnerNotice;
    public sealed record ManualResumeNeeded(string? SessionId) : RunnerNotice;
}
public sealed class SessionRunner
{
    public event Action<RunnerNotice>? Notice;
    public event Action<ICodexHost>? HostChanged;
    public bool IsRunning { get; }
    public Task<int> RunAsync(string projectDirectory, IReadOnlyList<string> arguments, CancellationToken ct);
    public Task<SwitchResult> SwitchToAsync(string account, CancellationToken ct);   // chuyển tay khi đang chạy
}
public sealed record AccountView(string Name, string? Email, bool IsActive, QuotaSnapshot? Quota);
public sealed class AccountManager
{
    public event Action? Changed;
    public IReadOnlyList<AccountView> Accounts { get; }
    public Task InitializeAsync(CancellationToken ct);      // gọi Recover
    public Task RefreshAsync(CancellationToken ct);
    public Task AddAsync(string name, bool useCurrent, CancellationToken ct);
    public Task ReLoginAsync(string name, CancellationToken ct);
    public Task<SwitchResult> UseAsync(string name, CancellationToken ct);
    public void Remove(string name);
}
```

- [ ] **Step 1: Viết test với FakeCodex, chạy và thấy thất bại**

```csharp
Exhausted_account_switches_and_resumes_same_session()   // nhật ký: a rồi b, "resume <id>", không có prompt
Waits_for_turn_to_end_before_stopping()
Unsupported_model_is_replaced_by_default_of_new_account_and_reported()
Supported_model_is_kept()
Interactive_codex_always_gets_no_daemon()
Unknown_session_id_does_not_switch()
Suspected_but_not_confirmed_does_not_switch()
Unknown_quota_does_not_switch()
All_exhausted_keeps_codex_open_and_notifies_once()      // không vòng lặp
Blocked_switch_keeps_current_codex_running()
Exhausted_at_startup_switches_before_launch()
Unsafe_arguments_raise_ManualResumeNeeded_and_keep_codex_open()
User_exit_does_not_restart_codex()
Two_runners_switching_together_do_not_switch_twice()
Refresh_runs_at_most_one_read_per_account()
```

- [ ] **Step 2: Viết phần thực thi**

Kiểm tra mọi điều kiện chặn **trước khi** đóng Codex, rồi kiểm tra lại sau khi đóng. Nếu lần kiểm tra sau thất bại, mở lại đúng phiên bằng tài khoản cũ. Model của phiên là `turn_context.payload.model` cuối cùng (`SessionWatcher.Model`); so với `model/list` của tài khoản mới, đọc qua `AppServerClient`. Nếu lượt không kết thúc, không tự đóng; giao diện hiện nút **Chuyển ngay**. `RefreshAsync` đọc tối đa 3 tài khoản cùng lúc.

- [ ] **Step 3: Chạy toàn bộ `dotnet test`:** PASS
- [ ] **Step 4: Commit** `feat: switch accounts automatically on quota exhaustion`

---

## Giai đoạn C: giao diện và phát hành

### Task 10: Giao diện tài khoản dùng chung

**Files:**
- Create: `src/Cxm.UI/{AccountsPanel,AddAccountDialog,QuotaBar}.razor`, `src/Cxm.UI/QuotaText.cs`, `src/Cxm.UI/wwwroot/cxm.css`
- Test: `tests/Cxm.Tests/UI/AccountsPanelTests.cs`, `tests/Cxm.Tests/UI/QuotaTextTests.cs`

**Interfaces:**
- Consumes: `AccountManager`
- Produces: `<AccountsPanel OnUse="Func<string, Task<SwitchResult>>" />`

- [ ] **Step 1: Viết test bUnit, chạy và thấy thất bại**

```csharp
Shows_remaining_percent_not_used_percent()     // đã dùng 40 → "còn 60%"
Window_labels_follow_duration()                // 300 → "5 giờ", 10080 → "Tuần", khác → "N giờ" hoặc "N ngày"
Shows_status: "sẵn sàng", "hết quota", "cần đăng nhập lại", "không rõ"
Active_account_has_no_remove_button()
Remove_asks_for_confirmation()
Invalid_name_shows_message_and_does_not_login()
Blocked_switch_shows_reason()
```

- [ ] **Step 2: Viết component**

Theo hình trong spec. Hỗ trợ sáng và tối theo hệ thống, dùng được bằng bàn phím, trạng thái không chỉ phân biệt bằng màu. Tài khoản cần đăng nhập lại có nút **Đăng nhập lại**.

- [ ] **Step 3: Chạy `dotnet test --filter UI`:** PASS
- [ ] **Step 4: Commit** `feat: add shared accounts UI`

### Task 11: App desktop hoàn chỉnh

**Files:**
- Create: `src/Cxm.Desktop/Components/{Workspace,FirstRun,NoticeBar}.razor`, `src/Cxm.Desktop/Services/{FolderPicker,SingleInstance}.cs`
- Modify: `src/Cxm.Desktop/{MauiProgram.cs,App.xaml.cs,MainPage.xaml}`, `src/Cxm.Desktop/Components/TerminalPane.razor`
- Test: `tests/Cxm.Tests/UI/{FirstRun,NoticeBar}Tests.cs` (hai component này đặt trong `Cxm.UI` để test được)

**Interfaces:**
- Consumes: `SessionRunner`, `AccountManager`, `ConPtyHost`, `AccountsPanel`

- [ ] **Step 1: Viết test, chạy và thấy thất bại**

```csharp
Risk_warning_blocks_until_accepted_and_is_remembered()
Missing_codex_shows_install_help_and_recheck()
Existing_login_offers_to_save_it()
Notice_texts:
  "Đã chuyển từ acc1 sang acc2. Nếu câu lệnh vừa rồi chưa xong, hãy gửi lại."
  "Mọi tài khoản đều hết quota. acc3 hồi sớm nhất lúc 15:40."
  "acc2 không dùng được model gpt-x, nên phiên này chuyển sang gpt-y."
  "Các cửa sổ Codex khác vẫn dùng tài khoản cũ cho đến khi bạn mở lại chúng."
```

Cảnh báo rủi ro: "Điều khoản của OpenAI cấm lách giới hạn sử dụng. Luân phiên nhiều tài khoản để có thêm quota có thể khiến các tài khoản này bị khóa. Bạn tự chịu trách nhiệm khi dùng tính năng này."

- [ ] **Step 2: Viết app**

Bố cục hai cột theo spec. **Phiên mới** chạy `codex`, **Mở phiên cũ** chạy `codex resume`. Nhớ 10 thư mục gần nhất. Làm mới quota khi mở app, khi bấm nút, và mỗi 5 phút. Mở app lần hai thì đưa cửa sổ đang có lên trước. Đóng app khi Codex đang chạy thì hỏi xác nhận.

- [ ] **Step 3: Kiểm tra tay với FakeCodex rồi Codex thật**

Lần mở đầu tiên, thêm tài khoản, mở phiên, chuyển tay khi đang có phiên, tự chuyển (FakeCodex), mọi tài khoản đều hết, đóng app. Chụp màn hình từng bước.

- [ ] **Step 4: Commit** `feat: complete desktop app`

### Task 12: Bộ cài và CI/CD

**Files:**
- Create: `installer/CodexManager.iss`, `installer/build.ps1`, `README.md`
- Create: `.github/workflows/ci.yml`, `.github/workflows/release.yml`, `global.json`

- [ ] **Step 1: Viết `build.ps1`**

Chạy test, rồi:

```powershell
dotnet publish src/Cxm.Desktop -f net10.0-windows10.0.19041.0 -c Release `
  -p:RuntimeIdentifierOverride=win-x64 -p:WindowsPackageType=None `
  -p:WindowsAppSDKSelfContained=true --self-contained
```

Sau đó gọi `ISCC.exe`. Kết quả: `artifacts/CodexManager-Setup-0.1.0-x64.exe`.

- [ ] **Step 2: Viết script Inno Setup**

`PrivilegesRequired=lowest`, cài vào `{localappdata}\Programs\Codex Manager`, có lối tắt Start Menu. Trình gỡ hỏi có xóa `~/.cxm` không, mặc định là giữ. Không bao giờ đụng `~/.codex`.

- [ ] **Step 3: Thử trong Windows Sandbox**

Máy sạch chưa có .NET và Codex: cài không cần quyền quản trị, app mở được và hiện hướng dẫn cài Codex, gỡ sạch. Ghi kết quả vào README cùng cách xử lý cảnh báo SmartScreen.

- [ ] **Step 4: Viết CI** (`ci.yml`)

Chạy khi push lên `main` và khi có pull request, trên `windows-latest`: cài .NET theo `global.json`, cài workload `maui-windows`, build Release, chạy `dotnet test`. Quyền chỉ `contents: read`. CI không dùng tài khoản Codex thật.

- [ ] **Step 5: Viết CD** (`release.yml`)

Chạy khi push tag `v*.*.*`. Phiên bản lấy từ tag và truyền vào `build.ps1 -Version`; tag sai dạng thì dừng. Chạy test, tạo bộ cài, tạo `SHA256SUMS.txt`, rồi đăng cả hai lên GitHub Release bằng `gh release create --generate-notes`. Tag có hậu tố như `v0.1.0-beta.1` thì đánh dấu prerelease. Chỉ job đăng bản phát hành có `contents: write`. Action bên ngoài ghim theo commit SHA. Có chỗ sẵn cho bước ký số, chưa bật.

- [ ] **Step 6: Commit** `build: add per-user installer and release pipeline`

- [ ] **Step 7: Thử trên GitHub** (cần người dùng đồng ý push)

Push nhánh, CI phải xanh. Push tag `v0.1.0-beta.1`, tải bộ cài từ Release, so SHA256 và cài thử.

### Task 13: Bản web và lệnh `cxm`

**Files:**
- Create: `src/Cxm.Web/{WebHost,OneTimeAccess}.cs`, `src/Cxm.Web/Components/App.razor`, `src/Cxm.Cli/{Program,ConsoleHost}.cs`
- Modify: `src/Cxm.Desktop/Components/Workspace.razor` (nút **Mở bản web**), `installer/CodexManager.iss` (kèm `cxm`, tùy chọn thêm vào PATH của người dùng)
- Test: `tests/Cxm.Tests/Web/WebSecurityTests.cs`, `tests/Cxm.Tests/Cli/CliTests.cs`

**Interfaces:**
- Consumes: `AccountManager`, `SessionRunner`, `AccountsPanel`
- Produces: `Task<RunningWeb> WebHost.StartAsync(AccountManager manager, CancellationToken ct)`; `RunningWeb(Uri OpenUrl) : IAsyncDisposable`; `ConsoleHost : ICodexHost`

- [ ] **Step 1: Viết test web, chạy và thấy thất bại**

```csharp
Listens_only_on_127_0_0_1()
Request_without_session_is_401()                       // gồm cả /_blazor
One_time_code_works_once_and_expires_after_60_seconds()
Foreign_Host_or_Origin_is_403()
Responses_never_contain_tokens()                       // đặt sẵn "SECRET-REFRESH", quét HTML và dữ liệu SignalR
Web_has_no_way_to_start_codex_session()
```

- [ ] **Step 2: Viết bản web**

Cổng ngẫu nhiên. Mã 256 bit đổi lấy cookie `HttpOnly`, `SameSite=Strict`, rồi chuyển hướng để bỏ mã khỏi thanh địa chỉ. Chuyển tay từ web khi app đang có phiên phải đi qua `SessionRunner.SwitchToAsync`.

- [ ] **Step 3: Viết test CLI, chạy và thấy thất bại**

```csharp
List_matches_spec_columns()
Add_use_remove_round_trip()
Unknown_words_are_passed_to_codex()        // cxm "sửa lỗi" → codex "sửa lỗi"
Exit_code_of_codex_is_returned()
Auto_switch_resumes_in_same_console()
```

- [ ] **Step 4: Viết CLI**

`ConsoleHost` cho Codex dùng thẳng console hiện tại, lưu chế độ console trước khi chạy và khôi phục sau khi đóng. `Ctrl+C` do Codex xử lý. Thông báo ghi ra stderr.

- [ ] **Step 5: Chạy toàn bộ `dotnet test`:** PASS
- [ ] **Step 6: Commit** `feat: add local web UI and cxm command`

### Task 14: Nghiệm thu với tài khoản thật

**Files:**
- Create: `docs/acceptance.md`

- [ ] **Step 1: Sao lưu**

Người dùng đồng ý, rồi sao lưu `~/.codex/auth.json` vào thư mục chỉ người dùng đọc được.

- [ ] **Step 2: Hoàn tất Task 1 Step 6 nếu còn thiếu**

Thêm dữ liệu hết quota thật vào fixtures và chạy lại `dotnet test`.

- [ ] **Step 3: Chạy từng mục "Hoàn thành khi" của spec**

Ghi đạt hoặc không đạt cùng bằng chứng vào `docs/acceptance.md`. Chuyển qua lại 10 lần, không lần nào phải đăng nhập lại. Có ít nhất một lần hết quota thật dẫn đến tự chuyển và mở lại đúng phiên.

- [ ] **Step 4: Tìm token bị lộ**

So chuỗi token của từng tài khoản với log, `artifacts/` và `docs/`, chỉ in số lần khớp. Kỳ vọng: 0.

- [ ] **Step 5: Commit** `docs: record acceptance results`
