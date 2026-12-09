# Tam görünümü programın kendisinin çizmesi planı

Kullanıcının isteği, 8 Aralık 2026: işin ayrıntıları gösterildi, plan kaydedildi; iş sonra sürdürülecek.
Kalan işlerdeki madde: `docs/remaining-work.md` › Performance › "The grid's first rows, the rest".

## Bağlam

Tam görünüm (sütunlu dosya listesi) bugün Avalonia'nın `DataGrid`'i: `src/NextCommander.App/Views/FilePanelView.axaml:142-194`
(`x:Name="Grid"`, `Classes="files"`, `ItemsSource="{Binding GridItems}"`, `SelectedItem="{Binding CursorItem, Mode=TwoWay}"`).
DataGrid ekrandaki her satır için yaklaşık 30 kontrol kuruyor (satır, hücreler, şablonlar, metin kutuları):

- Açılışta iki panelin ilk satırları gecikiyor. Simge kısmı 1 Aralık'ta tek kontrole indi (`Controls/FileIconControl`),
  açılış 866 → 798 ms; kalanın çoğu DataGrid'in kendi şablonları.
- Kaydırmada, klasör değişiminde, renk değişiminde her kontrol yeniden ölçülüyor.
- DataGrid satırları yeniden kurmasın diye `ViewModels/RowList.cs` geçici çözümü var (~250 ms / listeleme).

Kısa görünüm (`Controls/BriefListControl.cs`) ve küçük resimler (`Controls/ThumbnailListControl.cs`) zaten tek
kontrolle, `Render` içinde çiziliyor (`Controls/RenderedItems.cs` TextLayout önbelleği, `Controls/FileListAutomation.cs`).
Hedef: tam görünümü de aynı yönteme geçirmek.

## Yeni kontrol: `Controls/DetailListControl`

`BriefListControl` deseninde bir `Control`:
- Özellikler: `Items` (`IReadOnlyList<FileItemViewModel>?`), `CursorItem` (iki yönlü), `RowHeight`, `IsActivePanel`,
  `FirstRow` / `MaxFirstRow` (dikey kaydırma), `HorizontalOffset` (sütunlar taşınca), sütun tanımları (anahtar, başlık,
  genişlik, yıldız / sabit, hizalama, en küçük genişlik, sıralanabilir mi).
- Üyeler: `HitTest(point)`, `IsOnIcon(point)`, `NameRect(item)` (yeniden adlandırma ve tıklayıp adlandırma),
  `IsHeader(point)` / kaydırma çubuğu (bugünkü `IsListChrome` / `IsEmptyListArea`), `ScrollIntoView(item)`,
  `VisibleRows`, `RowRect(item)` (çerçeveyle seçme, tüm satırlar için hesaplanır).
- Olaylar: `HeaderClicked(key)`, `ColumnResized(key, width)` (yalnızca kullanıcının sürüklemesi).
- `RenderedItems` öğe başına iki metin yuvası tutuyor; sütun başına metin için genişletilecek (anahtar: öğe + sütun).

## Yeniden yazılacaklar (bugün DataGrid'in yaptıkları)

### 1. Sütunlar ve hücreler
- Name: `FileIconControl` çizimi (sistem simgesi ya da geometri, `IsLink` bağlantı işareti, `ShowHiddenMark` "!",
  `ShowIcon`, `FmIconSize` / `FmIconMargin`) + `ShownName`.
- Extension (`Extension`), Size (`SizeText`, sağa dayalı), Date (`DateText`), Attributes (`AttrText`, eş aralıklı
  yazı tipi, 12 pt).
- Özel sütunlar (`RebuildCustomColumns`, `axaml.cs:603-649`): `Custom[i]`, sayı / boyut sağa dayalı, başlık
  `spec.Header` › `field.DisplayName` › alan adı, Name ve Extension'dan sonra; `KeepStandardColumns` false iken
  Size / Date / Attributes gizli. Bugün bu hücreler `cell` sınıfını almıyor (işaret / gizli / kural rengi yok):
  yeni kontrolde aynı renkleri almaları karar.
- Genişlikler: `ApplyColumnLayout` (`axaml.cs:566-601`): `ColumnLayout` (Fit, Extension sütunu, genişlikler) ve
  `FolderColumnWidths` (klasörün kendi genişlikleri; Name yalnızca klasör tutmuyorsa yıldız). En küçük: Name 120, özel 30.
- Metin "…" ile kesilir; hücre iç boşluğu 6.

### 2. Başlık
- Tıklayınca sıralama: yerleşik sütun `SetSort`, özel sütun `SetSortField` (`OnGridSorting`, `axaml.cs:684-695`);
  ▲ / ▼ işareti (`UpdateHeaders`, `axaml.cs:651-671`, `SortChanged`).
- Kenarı sürükleyerek boyutlandırma + klasöre göre hatırlama (`FilePanelView.FolderViews.cs`: `RecordColumnWidth`;
  yeni kontrolde `ColumnResized` olayı yeter, basma / bırakma karşılaştırması gerekmez).
- `ShowColumnHeaders` kapalıyken başlık yok (`noheaders`). Başlıkta sağ tık menüsü açılmaz.
- Sütun sırasını sürüklemek bugün açık ama kaydedilmiyor: kaldırılacak mı, kaydedilecek mi karar verilecek.

### 3. Satırların görünümü
- `FmRowHeight`, `FmPanelFontFamily`, `FmPanelFontSize` (`App.axaml.cs` `ApplyIconSettings`, `ApplyPanelFont`).
- Dönüşümlü arka plan (`FmListBackground2Brush`; bugün `LoadingRow`'daki `alt` sınıfı), panelin kendi arka planı
  (`ApplyViewModeBackground`).
- Grup başlığı: `FmPanelHeaderBrush`, kalın; metin "▾ / ▸ başlık", Size sütununda "(sayı)".
- Fare üzerindeki satır (`DataGridRowHoveredBackgroundColor`).
- İmleç: yuvarlak köşe 4, `NcMwCursorBrush` dolgu + `NcMwCursorLineBrush` 1 px kenar; etkin olmayan panelde
  `NcMwCursorInactiveBrush` / `...LineBrush`; yüksek kontrastta imleç metni `FmCursorTextBrush`.
- Metin rengi sırası: `RuleBrush` < `FmHiddenBrush` < `FmMarkedBrush` (kalın); ters seçimde (`invsel`) işaretlilerin
  arka planı `FmMarkedBrush`, metni `SystemControlBackgroundAltHighBrush`.
- `Styles/NextCommanderStyles.axaml:42-155` ve `1282-1331` DataGrid stilleri; `Services/ColorThemes.cs:72-80`'in
  yazdığı `DataGrid*` anahtarları yeni kontrole bağlanacak (ya da kendi anahtarlarına taşınacak; testler bazılarını okuyor).

### 4. Klavye (`OnListKeyDown`, `axaml.cs:1214-1302`)
- Tam görünümde yukarı / aşağı / PgUp / PgDn bugün DataGrid'in kendi gezinmesi: artık `VisibleRows` ile bizim.
- Home / End, Shift+yukarı / aşağı, Enter, Back, Space, Insert zaten görünüm modelinde.
- Sol / sağ yutulur. `ExtraLinesAroundCursor` (`KeepLinesAroundCursor`, `axaml.cs:707-724`) `ScrollIntoView` ile.

### 5. Fare (`OnGridPointerPressed`, `axaml.cs:1093-1138`; çizilen listeler: `OnDrawnListPointerPressed`, 1141-1171)
- Tıklama imleci taşır (bugün DataGrid'in seçimi yapıyor; çizilen listeler `CursorItem`'ı kendileri koyuyor).
- Çift tık açar, tek tıkla açma ayarı, Ctrl / Cmd / Shift işaretleme (`HandleClickModifiers`).
- Sağ tuşla işaretleme, 600 ms basılı tutunca menü, sağ tuşla boyama (`OnRightPaintMoved`), Mac ikincil tık.
- Simgeye tıklayınca seçme (`IconClickSelects`, `IsOnIcon`).
- Boş alanda çerçeveyle seçme (`FilePanelView.RubberBand.cs`: bugün yalnızca görünen `DataGridRow`'lar; yeni kontrol
  `RowRect` ile bütün satırları hesaplar).
- Sürükleme başlatma; bırakmada hedef klasör satırı (`ResolveDropTarget`, `DragDrop.cs:140-183`: `HitTest`).
- Tekerlek ile kaydırma; dikey ve yatay kaydırma çubukları (kısa görünümdeki gibi XAML'de `ScrollBar`).

### 6. Diğer
- Yerinde yeniden adlandırma: `NameArea` (`Rename.cs:74-93`) yeni kontrolde `NameRect(item)`; tıklayıp adlandırma
  (`ClickRename.cs`) aynı dikdörtgeni kullanır.
- İpuçları (`OnGridPointerMovedForTip`, `TipFor`, `axaml.cs:244-278`): kesilmiş metin (TextLayout'un kesildiğini
  bilmek gerekir) ve açıklama (`CommentOf`). `TipFor` bugün `TextBlock` alıyor; imzası değişecek.
- Çeviri: dosya adları çevrilmemeli (bugün `DataGridCell` / `cell` atlanıyor, `Services/UiLocalization.cs:383`);
  çizilen metin çeviri kancasından geçmez, başlık metinleri ise çevrilmeli (`s_headers`).
- Ekran okuyucu: `FileListAutomationPeer` tam görünüme de bağlanır (bugün DataGrid'in kendi eşleri).
- Kalkacaklar (son adımda): `RowList` (doğrudan `Items`), DataGrid paketi ve teması (`App.axaml:136`,
  `NextCommander.App.csproj:22` ve ReadyToRun listesi), DataGrid stilleri.

## Adımlar

Her adımda program çalışır kalır; yeni kontrol bir ayarla açılan deneysel bir seçenek olarak gelir, DataGrid son adımda kalkar.

| Adım | İçerik |
|---|---|
| 1 | Çizim: sütunlar, satır renkleri, imleç, simgeler, grup başlıkları, kaydırma. Ayarla açılır. |
| 2 | Klavye ve fare: imleç, işaretleme, sağ tuş, çift tık, çerçeveyle seçme, sürükleme. |
| 3 | Başlık: sıralama, boyutlandırma, klasöre göre genişlik, başlığı gizleme. |
| 4 | Yeniden adlandırma, ipuçları, bırakma hedefi, ekran okuyucu. |
| 5 | Testlerin taşınması, ölçüm (açılış, `FM_PERF_FILES=20000`), DataGrid'in kaldırılması, belgeler. |

### İlerleme (9 Aralık 2026, dal `feature/detail-list-control`, birleştirilmedi)

- Adım 1 ve 2 yapıldı, deneysel ayar `AppSettings.DrawnDetailList` (Seçenekler › Görünüm › Dosya görünümü, varsayılan kapalı;
  `PanelViewModel.IsFullGrid` / `IsFullDrawn` / `DetailItems` DataGrid ile çizilen listeyi XAML'de seçer).
- `Controls/DetailListControl` (başlık satırı, satırlar, imleç, dönüşümlü arka plan, ters seçim, yüksek kontrast, grup başlığı,
  yatay / dikey kaydırma), `Controls/DetailColumns` (DataGrid ile aynı ayarlardan sütunlar), `FileIconControl.Draw` (simge çizimi
  ortak), `RenderedItems` sütun başına metin yuvası.
- Klavye (yukarı / aşağı / PgUp / PgDn / Home / End, sol-sağ yutulur, `KeepLinesAroundCursor`) ve fare (tıklama, Ctrl / Shift,
  sağ tuşla işaretleme / boyama / basılı tutma, simge tıklaması, çerçeveyle seçme `RowsBetween` ile, sürükleme başlatma,
  bırakma hedefi, yerinde adlandırma dikdörtgeni `NameRect`) çizilen görünümde çalışıyor.
- Adım 3 yapıldı (başlık): tıklayınca sıralama (`HeaderClicked`, `FilePanelView.SortBy`: yerleşik sütun `SetSort`, özel sütun
  `SetSortField`, ikinci tık ters çevirir), kenarı sürükleyerek boyutlandırma (4 px tutma payı, boyutlandırma imleci, sürüklerken
  canlı; en küçük Name 120 / özel 30; bırakınca `ColumnResized` ve `RecordColumnWidth` ile klasöre kaydedilir; Name yıldız
  genişliğinde sürüklenirse klasör için sabit genişliğe döner, sabit sütun sürüklenirse Name dolduruyor), `ShowColumnHeaders`
  kapalıyken başlık / tutma / tıklama yok, başlıkta menü yok, kaydırılmış sütunlarda tutma kaydırmayı izler. Sütun sırası
  sürükleme yapılmadı (bugün de kaydedilmiyor).
- Adım 4 yapıldı: yerinde adlandırma (Shift+F6) ve tıklayıp adlandırma çizilen adın `NameRect`'iyle uçtan uca çalışıyor (görünüm
  dışındaki satır için önce kaydırılır); ipuçları (`DetailListControl.CellAt` / `IsTruncated` ← `RenderedItems.IsTrimmed`: TextLayout'un
  kesilip kesilmediği, `FilePanelView.TipAt` / `TipText`; DataGrid'in `TipFor(TextBlock, item)` imzası aynı kaldı, ikisi aynı
  `TipText`'i kullanıyor; hücre değişince yeniden hesaplanır); çeviri (çizilen metin `TextBlock` kancasından geçmez: başlıklar
  `HeaderText` ile `Localizer.T`'den, dosya adları ham kalır); ekran okuyucu (`FileListAutomationPeer` çizilen listede, imleç
  hareketinde `CursorMoved`, adı kısa görünümdeki gibi).
- Adım 5 yapıldı (9 Aralık 2026): çizilen liste tek tam görünüm; DataGrid, `RowList`, deneysel `DrawnDetailList` ayarı ve DataGrid stilleri kaldırıldı
  (eski ayar dosyaları yüklenmeye devam eder); testler yeni API'ye taşındı; fare üstü satırı ve `ExtraLinesAroundCursor` çizilen listeye eklendi.
  DataGrid paketi ve teması Viewers eklentisinin `TableViewer`'ı için kalıyor.
  Özel sütunlar diğer hücrelerle aynı renkleri alıyor (açık karar: evet) ve 6 px iç boşluk kullanıyor.
- Ölçüm: 3.000 dosyalı klasörde çizilen listenin bir karesi ~10 ms (başsız yazılım çizimi); tam görünümün 20.000 dosyada bir karesi 8-12 ms (kısa görünüm 6-9 ms).
  Simgenin geometri kopyası kare süresini belirgin etkilemiyor; değiştirilmedi (PushTransform kalem kalınlığını da ölçeklerdi).

## Testler

DataGrid'e doğrudan bağlı yaklaşık 37 test satırı (10 dosya): `Phase1Tests` (çerçeve, Ctrl / Shift tık, imleç,
`FrameMs<DataGrid>`), `FolderViewTests` (başlık sürükleme, genişlikler), `UserFilesTests` (fare üstü rengi, sağ tık),
`ConfigColorTests` (imleç rengi, `alt`, `invsel`), `IconSelectionTests` (simge tıklama), `PanelPolishTests` (başlıkta
menü yok, etkin olmayan imleç), `ConfigFormatsTests` (sütun görünürlüğü / genişlik), `ThemeTests` (yüksek kontrast
imleç metni), `Phase6Tests` (özel sütun başlığı ve ▲), `PanelFocusTests` (odak). `TextBlock.cell`'e dayananlar:
`AutomationTests`, `ClickRenameTests`, `ConfigDisplayTests` (`TipFor`), `LocalizationTests`. Hepsi yeni kontrolün
API'sine (HitTest, NameRect, sütunlar) göre yeniden yazılır; eski ve yeni kontrol aynı klasörü çizip ekran
görüntüleri karşılaştırılır.

## Açık kararlar

- Sütun sırasını sürükleme: kaldırmak mı, kaydetmek mi.
- Özel sütunların işaret / gizli / kural renklerini alması (bugün almıyorlar).
- Deneysel ayarın adı ve yeri (Seçenekler › Görünüm).
