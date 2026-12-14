<div dir="rtl">

# nbrs.Drop

أداة ويندوز خفيفة ومجانية تعمل في الخلفية بأسلوب **الأيقونة العائمة (Floating Icon)**، تتيح تنفيذ عمليات سريعة وذكية على ملفات الـ PDF والملفات المتعددة محلياً بالكامل دون رفعها للإنترنت، مع استهلاك منخفض جداً للذاكرة في وضع الخمول.

## الميزات المنجزة حالياً

### المرحلة الأولى (MVP)
- **أيقونة عائمة عند حافة الشاشة:** قابلة للسحب والالتصاق التلقائي بالحافة اليمنى أو اليسرى، وتتفاعل عند سحب الملفات فوقها (`Drag-Over`).
- **قائمة طولية ذكية (Context-Aware Menu):** بتصميم Windows 11 Fluent (وضع داكن + دعم عربي RTL أصيل) تعرض الخيارات المناسبة لنوع العنصر المسحوب.
- **تقسيم الـ PDF مع التسمية المسبقة:**
  - عرض مصغرات الصفحات الفعلية بشكل غير متزامن عبر **PDFium**.
  - التسمية المباشرة لكل صفحة، أو **لصق قائمة أسماء دفعة واحدة** (من إكسل/المفكرة)، أو استخدام **قالب التسمية الذكي** (`[الاسم]` و `[الرقم]`).
  - استبعاد الصفحات غير المطلوبة، ومنع الكتابة فوق الملفات بإضافة ترقيم تلقائي للأسماء المكررة.
  - تقسيم فعلي سريع دون فقدان الجودة عبر **QPDF** وحفظ الناتج في مجلد فرعي مع زر لفتح المجلد مباشرة.

### المرحلة الثانية (2-أ): تجربة السحب المتقدمة والملفات المتعددة
- **السلة المؤقتة (Hold / Drop Shelf):** تجميع ملفات من مجلدات مختلفة مع عدّاد (Badge) على الأيقونة العائمة لتنفيذ عمليات جماعية عليها.
- **سحب الناتج مباشرة (Drag-Out):** بعد دمج PDF أو ضغط ZIP، تدخل الأيقونة وضع *"جاهز للسحب"* لمدة 15 ثانية لإفلات الناتج مباشرة في المتصفح أو البريد أو أي مجلد.
- **عمليات الملفات المتعددة:**
  - **دمج ملفات PDF:** دمج فوري بالترتيب الحالي أو عبر نافذة ترتيب بالسحب والإفلات.
  - **ضغط ZIP:** ضغط سريع في أرشيف `.zip` واحد بجوار الملف الأول.
  - **إعادة تسمية جماعية:** إضافة بادئة/لاحقة، تاريخ اليوم، أو ترقيم تسلسلي مع معاينة فورية.

## التقنيات المستخدمة (Tech Stack)

- **الواجهة والنظام:** `.NET 8 (LTS)` + `WPF` + `WPF-UI 4.3` (Fluent Design / Acrylic) + `CommunityToolkit.Mvvm`
- **عزل المعالجة (Worker Isolation):** تشغيل محركات المعالجة الثقيلة في عملية مستقلة (`nbrs.Drop.Worker`) تتواصل عبر NDJSON (`stdin`/`stdout`) وتُغلق فور انتهاء المهمة لتفريغ الذاكرة بالكامل.
- **محركات المعالجة المحلية:** `PDFiumCore` (توليد المصغرات) و `QPdfNet / QPDF` (تقسيم ودمج الـ PDF) و `System.IO.Compression` (ZIP).

## البناء والتشغيل

**المتطلبات:** Windows 10/11 و [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
# بناء الحل في وضع Release
dotnet build src/nbrs.Drop.sln -c Release

# تشغيل البرنامج
dotnet run --project src/nbrs.Drop.App/nbrs.Drop.App.csproj -c Release
```

</div>

---

# nbrs.Drop (English)

A lightweight, offline-first Windows background utility built around a **Floating Edge Icon** and a **Context-Aware Vertical Menu** for fast local PDF and multi-file workflows with minimal idle RAM usage.

## Implemented Features

- **Phase 1 (MVP):**
  - Edge-docked Floating Icon (`Drag-Over` & `Drag-Out` support, RTL Arabic Fluent Design UI).
  - Context-Aware Vertical Menu for PDF files.
  - **PDF Split with Pre-Naming:** Async page thumbnails via **PDFium**, per-page naming, bulk name-list paste, smart naming templates (`[الاسم]`, `[الرقم]`), page exclusion, duplicate-safe output naming, and lossless splitting via **QPDF**.
- **Phase 2-A (Advanced Drag & Multi-File Operations):**
  - **Hold / Drop Shelf** with live counter badge on the floating icon.
  - **Direct Drag-Out (`DoDragDrop`)** for single-file outputs (15s ready state).
  - **Multi-File Actions:** Instant or drag-reorder **PDF Merge** (QPDF), **ZIP Compression**, and **Batch Rename** with live preview.

## Architecture & Tech Stack

- **UI Shell:** `.NET 8 (LTS)`, `WPF`, `WPF-UI` (Fluent Design), `CommunityToolkit.Mvvm`
- **Out-of-Process Worker:** `nbrs.Drop.Worker` communicates over NDJSON (`stdin`/`stdout`) and exits immediately after preview/processing so heavy native memory is reclaimed by Windows.
- **Local Engines:** `PDFiumCore` (rendering), `QPdfNet` / `QPDF` (splitting & merging), `System.IO.Compression` (ZIP).

## Build & Run

Requires Windows 10/11 and the **.NET 8 SDK**.

```powershell
dotnet build src/nbrs.Drop.sln -c Release
dotnet run --project src/nbrs.Drop.App/nbrs.Drop.App.csproj -c Release
```

## License

Licensed under the [MIT License](LICENSE) — Copyright (c) 2026 **NBRS VibeCoding**.  
See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for open-source dependency attributions.
