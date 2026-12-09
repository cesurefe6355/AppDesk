# AppDesk

Windows 10 ve 11 için kurulu masaüstü programlarını ve Microsoft Store uygulamalarını simgeli bir ızgarada gösterir. Kurulum paketi x64 uygulamayı ve gerekli .NET çalışma zamanını içerir.

- Bir simgeye sol tıklayarak uygulamayı aç.
- Sağ tıklayarak veya **⋯** düğmesine basarak **Kaldır**, **Kapat** ve **Zorla kapat** seçeneklerine ulaş.
- **Ctrl+F** arama kutusuna gider. **F5** kurulu uygulamaları yeniden tarar. Sol menüden masaüstü uygulamalarını ve Microsoft Store uygulamalarını filtreleyebilirsin. **Açık uygulamalar** görünümü, penceresi açık olan ve arka planda çalışan uygulamaları listeler.
- Sık eriştiklerini sağ tık menüsünden **Favorilere ekle**. Favoriler yeniden başlatmada korunur. **Son açılanlar** AppDesk üzerinden açtığın uygulamaları gösterir.
- **Kategoriler** uygulamaları bilinen adlarına ve kurulum bilgilerine göre gruplar. Kartın sağ üst köşesindeki yeşil nokta arka planda çalışmayı gösterir.
- Aramanın yanındaki filtre menüsü en çok kullanılan, son kullanılan ve alfabetik sıralamayı, ayrıca çalışma durumuna göre filtrelemeyi sunar.
- **Sistem uygulamalarını göster** filtresi her açılışta kapalıdır. Etkinleştirildiğinde sistem ve başlatıcısız kayıtlar görünür, sol panele **Sistem uygulamaları** görünümü eklenir.
- Üstteki menü düğmesi veya **Ctrl+B** sol paneli kaydırarak açıp kapatır.
- İlk açılışta AppDesk kurulu uygulamaları tarar ve listeyi kaydeder. Sonraki açılışlarda kayıtlı liste gösterilir ve arka planda güncellenir. Yenile düğmesi veya **F5** tarama ilerlemesini gösterir.
- Başarılı açma istekleri yerel olarak **%LOCALAPPDATA%\AppDesk\usage.json** dosyasına kaydedilir. Uygulama başlangıçta en çok kullanılanları üste taşır.
- Izgara ekrana yakın satırları oluşturur ve pencere boyutuna göre sütun sayısını ayarlar.
- Izgara, menü ve simge animasyonları Windows’un animasyon ayarına uyar.

Masaüstü envanteri, Windows’a kurulum kaydı ekleyen uygulamaları kapsar. Başlatıcı ya da çalışan işlem eşleştirilemediğinde ilgili eylem için bilgi gösterilir. **Kaldır**, kayıtlı kaldırma aracını veya Store paketinin Windows kaldırma işlemini kullanır. Uygun olduğunda Windows Ayarları bağlantısı sunulur.

## Geliştirme

    dotnet build AppDesk.csproj -c Release
    dotnet publish AppDesk.csproj -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o obj/publish/win-x64
    & 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe' .\Setup.iss

Kurulum dosyasının yolu **release/AppDesk-Kurulum-x64.exe**.
