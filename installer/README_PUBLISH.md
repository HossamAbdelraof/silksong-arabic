# دليل بناء ونشر مثبّت تعريب Hollow Knight: Silksong

## 1. فكرة عمل المثبّت (`SilksongArabicSetup.py`)
المثبّت لا يحتوي على أي ملفات محمية بحقوق نشر من اللعبة نفسها (`resources.assets` أو `.bundle`)، بل يقوم عند المستخدم بـ:
1. أخذ نسخة احتياطية من ملفّي المستخدم الأصليين داخل `ArabicPatch_Backup\`.
2. قراءة نصوص `EN_*` من نسخة المستخدم نفسها، وتطبيق التعريب العربي + معالجة الربط واتجاه النص على خانة الروسية `RU_*` فقط (لذلك يعمل مع **Steam / Xbox Game Pass / GOG** ومع التحديثات المستقبلية بدون الحاجة لإعادة رفع ملفات اللعبة).
3. حقن أطلس الخط العربي في `fonts_assets_russian.bundle`.
4. توفير زر **استعادة الأصل (Uninstall)** لإرجاع اللعبة لحالتها الأصلية بضغطة واحدة.

## 2. خطوات إنشاء ملف `Silksong_Arabic_Setup.exe`
1. إذا عدّلت أي ملف ترجمة في `translations_ar\`، شغّل أولاً:
   ```bat
   python scripts\export_installer_pack.py
   ```
2. افتح المجلد `installer\` وشغّل:
   ```bat
   build_setup_exe.bat
   ```
3. سينتج ملف تنفيذي واحد مستقل في:
   `installer\dist\Silksong_Arabic_Setup.exe`
4. *(اختياري)* إذا أردت شكل Setup تقليدي (Next → Install → Finish) مع صفحة حقوق وقبول، يمكنك تغليف `Silksong_Arabic_Setup.exe` باستخدام برنامج **Inno Setup** المجاني.

## 3. تنبيه مهم جداً قبل النشر العام (الخط وحقوق النشر)
- **لا تنشر أبداً** ملفات `resources.assets` أو `fonts_assets_russian.bundle` الخاصة باللعبة — انشر **ملف الـ Setup فقط** (حجمه صغير بضعة ميجابايت وقانوني مثل أدوات الباتش).
- **ترخيص الخط العربي:** الحزمة الحالية استُخرجت من خط ويندوز `Arabic Typesetting` (`arabtype.ttf`) بناءً على اختيارك للاستخدام الشخصي. **قبل النشر العام على Nexus Mods أو GitHub**، يُنصح بتوليد `arabic_sdf_pack.npz` من خط مفتوح المصدر مرخّص مجاناً للتوزيع مثل **Amiri** أو **Noto Naskh Arabic** (بتعديل `FONT_PATH` في `scripts\build_arabic_font.py` ثم إعادة تشغيل `build_arabic_font.py` و`export_installer_pack.py`).
- **ملاحظة لمستخدمي Xbox Game Pass:** عند صدور تحديث رسمي للعبة، يُنصح المستخدم بالضغط على `استعادة الأصل (Uninstall)` داخل المثبّت قبل التحديث، ثم تشغيل `تثبيت التعريب (Install)` بعد انتهاء التحديث.
