# Lumi SQL Formatter & Smart Snippets (PHONGNT)

[![SSMS Support](https://img.shields.io/badge/SSMS-21%20%7C%2022%2B%20(x64)-007ACC.svg)](https://learn.microsoft.com/en-us/sql/ssms/download-sql-server-management-studio-ssms)
[![VSIX Version](https://img.shields.io/badge/version-1.1.10-2D7D9A.svg)](https://github.com/nguyenthanhphong0713/LumiSqlFormatter/releases)
[![Author](https://img.shields.io/badge/author-PHONGNT-107C41.svg)](https://github.com/nguyenthanhphong0713)

**[English](#english) | [Tiếng Việt](#tiếng-việt)**

---

<a name="english"></a>
## English

An extension for **SQL Server Management Studio 21 / 22+ (64-bit / x64)** built on the 64-bit Visual Studio Shell (VSSDK 17.0, `.NET Framework 4.8`), inspired by the core productivity features of **Redgate SQL Prompt**.

> [!IMPORTANT]
> **SSMS Compatibility:**
> - **Supported:** **SSMS 21** and **SSMS 22+** (**64-bit / `x64` / `amd64`**). Tested and packaged primarily for **SSMS 22**.
> - **Not Supported:** **SSMS 18, 19, and 20** (32-bit / `x86` Visual Studio 2017 Isolated Shell), because this extension targets `x64` (`amd64`) and references the 64-bit `Microsoft.VisualStudio.SDK` 17.0 and `Microsoft.SqlServer.TransactSql.ScriptDom` assemblies.

### Key Features

1. **Real-Time Auto-Capitalization:**
   - Automatically formats keywords, data types, and built-in functions as you type upon pressing trigger keys (`Space`, `Enter`, `Tab`, `,`, `;`, `)`).
   - Configurable casing styles: `UPPERCASE`, `lowercase`, or `PascalCase`.

2. **Comprehensive Dictionary (510+ T-SQL Keywords & Functions):**
   - Full T-SQL DQL, DML, and DDL syntax coverage (including `COLUMN`).
   - Window Functions, PIVOT/UNPIVOT, Transactions, Query & Table Hints, and SET Options.
   - 37 Data Types and 180+ T-SQL Built-in Functions.

3. **Strict Multi-Line Lexical Exclusions:**
   - Built on a snapshot-based Lexical State Machine (Microsoft ScriptDom Lexer integration).
   - Safely ignores: multi-line string literals (`'...'`, `N'...'`), escaped quotes (`''`), nested comments (`/* ... */`, `--`), and bracketed or double-quoted identifiers (`[...]`, `"..."`).

4. **T-SQL Variable & Temporary Table Protection:**
   - User-defined local variables (`@Year`, `@Date`, `@Status`, etc.) and temporary tables (`#Year`, `#Temp`) are strictly protected from accidental capitalization.

5. **System & User-Defined Stored Procedures and Functions Protection:**
   - **Pre-loaded System Catalog:** Over 150 standard system stored procedures (`sp_executesql`, `sp_send_dbmail`, `sp_helptext`...), extended procedures (`xp_cmdshell`...), and system functions (`fn_my_permissions`, `fn_virtualfilestats`...) are pre-loaded with their canonical system definition casing, remaining unaltered by Upper or Lower batch formatting or auto-capitalization.
   - **Dynamic Script Scanner:** Automatically strips comments and string literals to accurately scan and preserve the declared casing of procedures and functions (`CREATE/ALTER PROCEDURE/FUNCTION`, `EXEC/EXECUTE`, and schema calls like `dbo.MyFunc(...)`).
   - **Database Metadata Cache & Automatic Re-caching:** Background worker inspects `sys.all_objects` / `sys.objects` from the active SSMS connection into an in-memory cache. Automatically invalidates and re-caches whenever the active database context switches.
   - **Manual Cache Refresh:** Dedicated **Refresh Database Objects Cache** button in Options and context menu command allows on-demand background reloading of metadata without UI interruption.

6. **Smart Snippet Manager:**
   - **Instant Expansion:** Expand code templates immediately using `Tab` or `Enter` after typing the snippet prefix (e.g., `ssf`, `adrop`, `ct`, `ii`...). Supports final cursor positioning via `$CURSOR$`.
   - **Custom Snippet Directory:** Point your snippets library to any custom directory (OneDrive, Git repository, network share). Saved as individual `{prefix}.json` files (Redgate style) for seamless version control and team sharing.
   - **Quick Snippet Creation (`Ctrl+Alt+S`):** Highlight any query in the Query Editor and press `Ctrl+Alt+S` to open an instant snippet creator modal.
   - **IntelliSense Suggestion Popup:** Floating suggestion box appears next to the cursor showing matching snippets with live template preview.

7. **Modern Settings & ToolWindow UI:**
   - Integrated into SSMS at **Tools -> Options -> Lumi SQL Formatter -> General** and the dedicated **Lumi SQL Formatter & Snippet Manager** ToolWindow.
   - Unified WPF design system with balanced two-column layout, resizable splitters, pinned footer action bar, and Light/Dark theme support for live syntax preview and snippet editors.

8. **Context Menu Batch Formatting, Database Cache & Custom Shortcuts:**
   - **Lumi Format Uppercase (`Ctrl+Alt+U`):** Right-click on selected text (or whole document) -> select **Lumi Format Uppercase** to convert all keywords, data types, and functions to UPPERCASE, safely preserving comments, string literals, variables, temp tables, and system/user procedures and functions.
   - **Lumi Format Lowercase (`Ctrl+Alt+L`):** Right-click on selected text (or whole document) -> select **Lumi Format Lowercase** to convert all code text to lowercase, while strictly keeping the original format of `@variables`, table variables (`@TempTable`), `#temp` tables, and system/user procedures and functions.
   - **Refresh Database Objects Cache (`Ctrl+Alt+R`):** Right-click -> select **Lumi: Refresh Database Objects Cache** to inspect and cache all procedures & functions from the active database in background.
   - **Configurable Shortcuts:** View and rebind custom key combinations for all 4 commands (`Format Uppercase`, `Format Lowercase`, `Refresh DB Cache`, `Quick Snippet`) directly in Settings.

---

### Project Structure

```text
LumiSqlFormatter/
├── LumiSqlFormatter.sln                        # Visual Studio Solution
├── Deploy-To-SSMS22.ps1                        # Automated deployment script for SSMS 22 (x64)
├── Uninstall.ps1                               # Cleanup / uninstall script
├── HUONG_DAN_SU_DUNG.md                        # Comprehensive user guide (Vietnamese)
├── README.md                                   # Project overview (EN & VI)
└── LumiSqlFormatter/
    ├── LumiSqlFormatter.csproj                 # VSSDK 17.0 & SSMS x64 project (.NET 4.8)
    ├── source.extension.vsixmanifest           # VSIX Manifest (v1.1.10, amd64)
    ├── ExtensionPackage.cs                     # AsyncPackage registering Top-Menu, ToolWindow, OptionsPage
    ├── ExtensionPackage.vsct                   # Top-Level Menu "Lumi SQL" definitions
    ├── PostProcessVsix.ps1                     # SSMS VsixV2 packaging automation script
    ├── Models/                                 # CasingStyle, FormatterSettings, SnippetItem models
    ├── Services/                               # SettingsService, SqlTokenParsingService, SnippetService
    ├── Editor/                                 # TextViewCreationListener, KeyCommandFilter
    ├── UI/
    │   ├── Styles/ThemeStyles.xaml             # Shared WPF design tokens & control styles
    │   ├── Views/                              # SettingsView, QuickSnippetWindow, SnippetSuggestionPopup
    │   └── ViewModels/                         # SettingsViewModel, QuickSnippetViewModel
    └── Properties/                             # AssemblyInfo.cs (v1.1.10.0)
```

---

### Installation (SSMS 21 / 22+ x64)

1. Close all running instances of SQL Server Management Studio.
2. Download `LumiSqlFormatter.vsix` from [GitHub Releases](https://github.com/nguyenthanhphong0713/LumiSqlFormatter/releases) (or build from source to `LumiSqlFormatter\bin\Release\LumiSqlFormatter.vsix`).
3. **Recommended for SSMS 22+:**
   Run `Deploy-To-SSMS22.ps1` as **Administrator** in PowerShell. The script automatically extracts the `.vsix` into `C:\Program Files\Microsoft SQL Server Management Studio 22\Release\Common7\IDE\Extensions\LumiSqlFormatter`, clears `ComponentModelCache`, and runs `SSMS.exe /updateconfiguration`.
   *(Alternatively, double-click `.vsix` if your machine associates `.vsix` with an SSMS-compatible VSIX Installer; if VSIX Installer does not detect SSMS, use `Deploy-To-SSMS22.ps1`.)*
4. Restart SSMS to start using the extension.

> [!NOTE]
> For in-depth technical documentation, keyword catalogs, and version changelogs, please refer to [HUONG_DAN_SU_DUNG.md](HUONG_DAN_SU_DUNG.md).

---

<a name="tiếng-việt"></a>
## Tiếng Việt

Extension chuyên nghiệp cho **SQL Server Management Studio 21 / 22+ (64-bit / x64)** (Visual Studio Shell x64, `.NET Framework 4.8`), được thiết kế lấy cảm hứng từ các tính năng cốt lõi của **Redgate SQL Prompt**.

> [!IMPORTANT]
> **Tính tương thích phiên bản SSMS:**
> - **Hỗ trợ:** **SSMS 21** và **SSMS 22+** (kiến trúc **64-bit / `x64` / `amd64`**). Được kiểm thử và tối ưu triển khai cho **SSMS 22**.
> - **Không hỗ trợ:** **SSMS 18, 19 và 20** (kiến trúc 32-bit / `x86`, Visual Studio 2017 Isolated Shell), do extension được biên dịch cho `x64` (`amd64`) và sử dụng `Microsoft.VisualStudio.SDK` 17.0 cùng `Microsoft.SqlServer.TransactSql.ScriptDom` bản 64-bit.

### Tính Năng Nổi Bật

1. **Auto-Capitalization thời gian thực:** Tự động chuẩn hóa từ khóa khi kết thúc từ (`Space`, `Enter`, `Tab`, `,`, `;`, `)`) theo các chuẩn `UPPERCASE`, `lowercase`, hoặc `PascalCase`.
2. **Bộ từ điển 510+ Từ Khóa & Hàm T-SQL:** Bao gồm đầy đủ câu lệnh DQL/DML/DDL (kèm `COLUMN`), Window Functions, Pivot, Transaction, Hints, SET Options, 37 Data Types và 180+ Built-in Functions.
3. **Strict Multi-line Exclusions:** Bộ phân tích từ vựng (Lexical State Machine) trên Buffer Snapshot loại trừ an toàn: chuỗi ký tự nhiều dòng (`'...'`, `N'...'`), escape nháy kép (`''`), comment lồng nhau (`/* ... */`), và định danh trong ngoặc vuông (`[...]`, `"..."`).
4. **Bảo vệ biến T-SQL & Bảng tạm:** Các biến cục bộ `@Year`, `@Date`, `@Status`... và bảng tạm `#Year` không bao giờ bị viết hoa nhầm thành từ khóa SQL.
5. **Quét & Nạp sẵn Stored Procedures & Functions (Database Metadata Cache):**
   - **Nạp sẵn 150+ SP/Func hệ thống:** Nạp sẵn các thủ tục và hàm chuẩn (`sp_executesql`, `sp_send_dbmail`, `xp_cmdshell`, `fn_my_permissions`...) với định dạng canonical của hệ thống; không bị tác động sai lệch khi thực hiện Upper hay Lower.
   - **Quét động thủ tục/hàm trong file (Script Scanner):** Tự động bóc tách và loại bỏ chú thích/chuỗi ký tự, nhận diện khai báo `CREATE/ALTER PROCEDURE`, `CREATE/ALTER FUNCTION`, lời gọi `EXEC/EXECUTE` hoặc `dbo.Func(...)` để bảo toàn format khai báo trên toàn bộ câu lệnh.
   - **Cơ chế Cache Database Metadata & Tự động Re-cache:** Tự động truy vấn ngầm `sys.all_objects` / `sys.objects` từ phiên kết nối SSMS hiện tại; tự động làm mới và xóa cache cũ khi người dùng chuyển sang database khác.
   - **Làm mới Cache chủ động (Manual Refresh):** Bổ sung nút **"Làm Mới Cache Database"** trong cài đặt và lệnh **"Lumi: Refresh Database Objects Cache"** trên Menu chuột phải và menu Lumi SQL.
6. **Smart Snippet Manager:**
   - Kích hoạt nhanh template bằng phím `Tab` hoặc `Enter` khi gõ prefix (ví dụ: `ssf`, `adrop`, `ct`, `ii`...). Hỗ trợ vị trí đặt con trỏ cuối cùng `$CURSOR$`.
   - **Tùy chỉnh thư mục Snippet (Custom Directory):** Cho phép trỏ tới bất kỳ thư mục nào (OneDrive, Git repo, Shared drive...). Lưu dưới dạng từng file `{prefix}.json` độc lập (Redgate style).
   - **Khung nhập nhanh Snippet từ Editor (`Ctrl+Alt+S`):** Bôi đen đoạn code bất kỳ trong Query Editor, nhấn `Ctrl+Alt+S` để mở modal tạo nhanh template ngay lập tức.
   - **Suggestion Popup khi gõ:** Popup IntelliSense nổi lên ngay cạnh con trỏ soạn thảo hiển thị danh sách gợi ý và xem trước code template.
7. **Giao diện cài đặt hiện đại:** Tích hợp trong SSMS tại **Tools -> Options -> Lumi SQL Formatter -> General** và cửa sổ **Lumi SQL Formatter & Snippet Manager**, bố cục 2 cột cân đối với Live Preview thời gian thực, thanh thao tác ghim cố định và hỗ trợ Light / Dark theme.
8. **Định dạng hàng loạt, Nạp Cache Database & Phím tắt cấu hình được:**
   - **Lumi Format Uppercase (`Ctrl+Alt+U`):** Chuột phải vào vùng chọn (hoặc toàn bộ file) -> chọn **Lumi Format Uppercase** để viết hoa toàn bộ từ khóa, hàm, kiểu dữ liệu, bảo vệ chuỗi, chú thích, biến, bảng tạm, thủ tục/hàm hệ thống và tự định nghĩa.
   - **Lumi Format Lowercase (`Ctrl+Alt+L`):** Chuột phải vào vùng chọn -> chọn **Lumi Format Lowercase** để chuyển mã sang chữ thường, đồng thời giữ nguyên định dạng của `@biến`, biến bảng tạm (`@TempTable`), `#bảng tạm` (`#TempTable`), thủ tục/hàm hệ thống và hàm tự khai báo.
   - **Làm mới Cache Database (`Ctrl+Alt+R`):** Chuột phải -> chọn **Lumi: Refresh Database Objects Cache** để quét ngầm toàn bộ metadata thủ tục & hàm của database active.
   - **Cấu hình phím tắt linh hoạt:** Cho phép xem và gán tổ hợp phím tắt tùy ý cho cả 4 thao tác (`Format Uppercase`, `Format Lowercase`, `Refresh DB Cache`, `Quick Snippet`) trực tiếp trong phần Cài đặt.

---

### Hướng Dẫn Cài Đặt (SSMS 21 / 22+ x64)

1. Đóng hoàn toàn các cửa sổ SSMS đang chạy.
2. Tải file `LumiSqlFormatter.vsix` tại [GitHub Releases](https://github.com/nguyenthanhphong0713/LumiSqlFormatter/releases) (hoặc tự build từ mã nguồn ra `LumiSqlFormatter\bin\Release\LumiSqlFormatter.vsix`).
3. **Cách khuyến nghị cho SSMS 22+:**
   Chạy script `Deploy-To-SSMS22.ps1` bằng PowerShell với quyền **Administrator**. Script sẽ tự động giải nén `.vsix` vào `C:\Program Files\Microsoft SQL Server Management Studio 22\Release\Common7\IDE\Extensions\LumiSqlFormatter`, xóa `ComponentModelCache` và chạy `SSMS.exe /updateconfiguration`.
   *(Nếu chạy trực tiếp file `.vsix` bằng VSIX Installer mà không thấy nhận diện SSMS, hãy dùng `Deploy-To-SSMS22.ps1`.)*
4. Khởi động lại SSMS để bắt đầu sử dụng.

> [!NOTE]
> Để xem chi tiết hướng dẫn sử dụng tất cả tính năng, danh mục 510+ từ khóa, và nhật ký các phiên bản, vui lòng xem tại: [HUONG_DAN_SU_DUNG.md](HUONG_DAN_SU_DUNG.md).
