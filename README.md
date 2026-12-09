# AppDesk

Windows 10 ve 11 için kurulu masaüstü programlarını ve Microsoft Store uygulamalarını simgeli bir ızgarada gösteren modern bir uygulama yöneticisi. Kurulum paketi, `win-x64` uygulamasını ve gerekli .NET çalışma zamanını bir arada sunar.

![AppDesk Ekran Görüntüsü](arayuz.png)
<!-- Ekran görüntüsü dosyasının adını ve yolunu repondaki dosya adına göre güncellemeyi unutma -->

## Özellikler

- **Hızlı Başlatma ve İşlemler:** Bir simgeye sol tıklayarak uygulamayı açabilir; sağ tıklayarak veya **⋯** düğmesine basarak **Kaldır**, **Kapat** ve **Zorla kapat** seçeneklerine ulaşabilirsin.
- **Arama ve Yenileme:** **Ctrl+F** ile arama kutusuna odaklanabilir, **F5** veya yenile düğmesiyle kurulu uygulamaları yeniden tarayabilirsin.
- **Görünümler ve Kaynak Filtreleri:** Sol menü üzerinden **Tüm uygulamalar**, **Favoriler**, **Son açılanlar** ve **Açık pencereler** görünümlerine geçebilir; **Masaüstü** ve **Microsoft Store** kaynaklarına göre filtreleme yapabilirsin.
- **Kategoriler:** Uygulamalar bilinen adlarına ve kurulum bilgilerine göre *Oyunlar, Tarayıcılar, İletişim, Medya, Geliştirme, Araçlar* ve *Diğer* başlıkları altında gruplanır.
- **Çalışma ve Arka Plan Durumu:** Kart üzerindeki durum etiketleri ve sağ üst köşedeki yeşil gösterge, uygulamanın açık olduğunu veya arka planda çalıştığını gösterir.
- **Sıralama ve Durum Filtreleme:** Arama alanının yanındaki filtre menüsü; *en çok kullanılan*, *son kullanılan* ve *alfabetik* sıralama ile çalışma durumuna göre filtreleme sunar.
- **Sistem Uygulamaları:** **Sistem uygulamalarını göster** filtresi her açılışta kapalıdır. Etkinleştirildiğinde sistem ve başlatıcısız kayıtlar görünür ve sol panele **Sistem uygulamaları** görünümü eklenir.
- **Esnek Arayüz ve Animasyonlar:** Üstteki menü düğmesi veya **Ctrl+B** ile sol panel açılıp kapatılabilir. Izgara pencere boyutuna göre sütun sayısını otomatik ayarlar; ızgara, menü ve simge animasyonları Windows'un animasyon ayarlarına uyum sağlar.

## Kullanım ve Veri Saklama

- **Önbellek ve Arka Plan Güncellemesi:** İlk açılışta kurulu uygulamalar taranıp kaydedilir. Sonraki açılışlarda kayıtlı liste anında gösterilir ve arka planda güncellenir.
- **Favoriler ve Kullanım İstatistikleri:** Sağ tık menüsünden favorilere eklenen uygulamalar yeniden başlatmalarda korunur. Başarılı açma istekleri yerel olarak `%LOCALAPPDATA%\AppDesk\usage.json` dosyasına kaydedilir ve sık kullanılan uygulamalar başlangıçta üste taşınır.
- **Kaldırma ve Eşleştirme:** Masaüstü envanteri Windows'a kurulum kaydı ekleyen uygulamaları kapsar. **Kaldır** seçeneği kayıtlı kaldırma aracını veya Store paketinin Windows kaldırma işlemini kullanır; uygun durumlarda Windows Ayarları bağlantısı sunar. Başlatıcı veya çalışan işlem eşleştirilemediğinde ilgili eylem için bilgilendirme gösterilir.

## Kısayollar

| Kısayol | İşlev |
| :--- | :--- |
| `Ctrl + F` | Arama kutusuna git |
| `Ctrl + B` | Sol paneli aç / kapat |
| `F5` | Kurulu uygulamaları yeniden tara |

## Geliştirme ve Derleme

Projeyi derlemek ve kurulum paketini oluşturmak için aşağıdaki komutları çalıştırabilirsin:

```powershell
dotnet build AppDesk.csproj -c Release
dotnet publish AppDesk.csproj -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o obj/publish/win-x64
& 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe' .\Setup.iss