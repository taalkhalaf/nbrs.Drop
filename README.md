<div dir="rtl">

# nbrs.Drop (v1.0.0)

أداة ويندوز خفيفة ومفتوحة المصدر تعمل في الخلفية بأسلوب **الأيقونة العائمة (Floating Icon)**، تتيح تنفيذ عمليات سريعة وذكية على ملفات الـ PDF والصور والمجلدات محلياً بالكامل مع استهلاك منخفض جداً للذاكرة في وضع الخمول.

## الميزات المنجزة في الإصدار v1.0.0

### 1. تجربة السحب والإفلات الذكية
- **أيقونة عائمة عند حافة الشاشة:** قابلة للسحب والالتصاق التلقائي بالحافة اليمنى أو اليسرى، مع شفافية قابلة للتخصيص وأيقونة في شريط المهام (`System Tray`).
- **القائمة الطولية الذكية (Context-Aware Menu):** بتصميم Windows 11 Fluent (وضع داكن + دعم عربي RTL أصيل) تتبدل خياراتها تلقائياً حسب نوع العنصر المسحوب.
- **السلة المؤقتة (Hold / Drop Shelf):** تجميع ملفات من مجلدات مختلفة مع عدّاد (Badge)، ودعم **إعادة الترتيب بالسحب والإفلات**، و**المعاينة السريعة (`Quick Look`)** بالعين أو زر `Space` للصور والـ PDF.
- **اللصق المباشر من الحافظة (`Ctrl+V`):** لصق صورة مباشرة من الحافظة لإدخالها في السلة أو معالجتها فوراً، مع تنظيف تلقائي للملفات المؤقتة عند الإغلاق.
- **سحب الناتج مباشرة (`Drag-Out`):** وضع *"جاهز للسحب"* لإفلات الملف الناتج مباشرة في المتصفح أو البريد أو أي مجلد.
- **التراجع السريع (`Quick Undo`):** إمكانية التراجع بضغطة زر عن آخر عملية تنظيمية (إعادة التسمية الجماعية، التصنيف التلقائي، التسطيح).

### 2. أدوات ملف الـ PDF الواحد
- **تقسيم الـ PDF مع التسمية المسبقة:** مصغرات غير متزامنة عبر **PDFium**، تسمية مباشرة، **لصق قائمة أسماء دفعة واحدة**، و**قالب التسمية الذكي** (`[الاسم]`، `[الرقم]`)، مع منع التكرار وتقسيم عبر **QPDF**.
- **ضغط الحجم:** 3 مستويات (`عالٍ للإيميل`، `متوسط`، `خفيف`) مع تقرير التوفير.
- **تحويل إلى صور:** تصدير `JPG` أو `PNG` في مجلد فرعي جديد.
- **تنظيم الصفحات السريع:** حذف، تدوير `90°`، وإعادة ترتيب بالسحب والإفلات.
- **تسطيح الملف (`Flatten`)** و**تحويل للأبيض والأسود (`Grayscale`)**.
- **الحماية والفك:** وضع كلمة مرور 256-bit أو إزالتها عبر QPDF.
- **العلامة المائية والترقيم العربي:** نص علامة مائية + ترقيم صفحات بأرقام عربية (`١ / ٥`) عبر `SkiaSharp` + `HarfBuzzSharp`.

### 3. أدوات الصور و `Scan to PDF`
- **قص وتحسين كمستند (أسلوب CamScanner):** قص منظور بـ 4 نقاط مع **عدسة مكبرة (Loupe)**، 3 فلاتر (`أصلي`، `مستند ملوّن واضح`، `أبيض وأسود حاد`) عبر **OpenCvSharp4**، تدوير `90°`، وتصدير كملف `A4 PDF`.
- **تحويل الصيغة الفوري:** `JPG`، `PNG`، `WebP`، `ICO`.
- **تغيير الأبعاد وتقليل الحجم:** `50%`، `1080px`، أو مقاس مخصص مع تقرير التوفير.
- **مسح البيانات الوصفية (`Strip EXIF`)** و**دمج الصور في ملف PDF واحد**.

### 4. أدوات المجلدات والملفات المتعددة
- **دمج PDF** (فوري أو مع إعادة الترتيب)، **ضغط ZIP** (سريع أو بكلمة مرور `AES-256` عبر `SharpZipLib`)، و**إعادة تسمية جماعية** مع معاينة فورية.
- **تصنيف وترتيب تلقائي** (حسب النوع أو التاريخ)، **دمج محتويات المجلد في PDF**، **تسطيح المجلد (`Flatten`)**، و**تنظيف المكرر والفارغ** بفحص بصمة `SHA-256` والنقل الآمن لسلة المحذوفات.

### 5. السحابة الشخصية والإعدادات والضغط التلقائي
- **التخزين السحابي عبر Supabase Storage:** رفع فوري ونسخ الرابط (عام دائم، أو مؤقت 24 ساعة / 7 أيام عبر Signed URLs)، مع سجل آخر 20 ملفاً وإمكانية الحذف من السحابة، وتشفير مفتاح الـ API محلياً عبر **Windows DPAPI (`CurrentUser`)**.
- **الضغط التلقائي بعد التعديل (`Auto-ZIP`):** ضغط المخرجات المتعددة تلقائياً في ملف ZIP واحد مع خيار حذف الملفات الوسيطة.
- **نافذة إعدادات شاملة:** التشغيل التلقائي مع ويندوز، شفافية الأيقونة، مدة `Drag-Out`، مجلد الحفظ الافتراضي، وجودة الصور.

## التقنيات المستخدمة (Tech Stack)

- **الواجهة والنظام:** `.NET 8 (LTS)` + `WPF` + `WPF-UI 4.3` + `WPF-UI.Tray` + `CommunityToolkit.Mvvm` + `Windows DPAPI`
- **عزل المعالجة:** `nbrs.Drop.Worker` (تواصل NDJSON عبر `stdin`/`stdout` وتفريغ كامل للذاكرة فور انتهاء المهمة)
- **محركات المعالجة المحلية:** `PDFiumCore`، `QPdfNet / QPDF`، `SkiaSharp` + `HarfBuzzSharp`، `OpenCvSharp4`، `SharpZipLib`

## البناء والتشغيل

```powershell
# بناء الحل في وضع Release
dotnet build src/nbrs.Drop.sln -c Release

# تشغيل البرنامج
dotnet run --project src/nbrs.Drop.App/nbrs.Drop.App.csproj -c Release
```

</div>

---

# nbrs.Drop (v1.0.0 — English)

A lightweight, offline-first Windows background utility built around a **Floating Edge Icon** and a **Context-Aware Vertical Menu** for fast local PDF, image, and folder workflows with minimal idle RAM usage.

## Key Features (v1.0.0)

- **Core UX:** Edge-docked floating icon with configurable idle opacity, System Tray menu, **Hold Shelf** with drag-to-reorder & **Quick Look** (`Space` / Eye icon), **Clipboard Image Paste** (`Ctrl+V`) with automatic temp cleanup, **Direct Drag-Out** (`DoDragDrop`), and one-click **Quick Undo** for organizational actions.
- **PDF Suite:** **Split with Pre-Naming** (async PDFium thumbnails, bulk paste, smart templates), **3-Level Compress** with savings report, **PDF to JPG/PNG**, **Organize Pages** (delete, rotate, reorder), **Flatten**, **Grayscale**, **256-bit Protect/Unlock**, and **Arabic Vector Watermark & Page Numbers** (`SkiaSharp` + `HarfBuzzSharp`).
- **Image Tools & Scan to PDF:** CamScanner-style **4-point perspective cropper** with magnifying loupe & **OpenCvSharp** enhancement filters exporting to **A4 PDF**, instant format conversion (`JPG`, `PNG`, `WebP`, `ICO`), resize (`50%`, `1080px`, custom) with savings report, EXIF stripping, and Images-to-PDF.
- **Folder & Batch Tools:** Instant/reorder **PDF Merge**, **ZIP** (including **AES-256 password-protected** via `SharpZipLib`), **Batch Rename**, **Auto-Sort** (by type or date), **Folder Flatten**, and **SHA-256 Duplicate & Empty Folder Cleaner** (moves duplicates safely to the Windows Recycle Bin).
- **Personal Cloud & Settings:** **Supabase Storage** upload & link sharing (public or 24h/7d signed URLs) with **Windows DPAPI** key encryption, 20-item upload history with remote delete, **Post-Action Auto-ZIP** pipeline, and a 5-tab Fluent Settings window.

## Build & Run

Requires Windows 10/11 and the **.NET 8 SDK**.

```powershell
dotnet build src/nbrs.Drop.sln -c Release
dotnet run --project src/nbrs.Drop.App/nbrs.Drop.App.csproj -c Release
```

## License

Licensed under the [MIT License](LICENSE) — Copyright (c) 2026 **NBRS VibeCoding**.  
See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for open-source dependency attributions.
