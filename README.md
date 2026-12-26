# UDP Radio

Yerel ağdaki UDP trafiğini radyo gibi tarayan program. Kanal = port. Yakaladığı mesajları gösterir; bir kanalda dururken yazdığınız mesajı ağdaki herkese yayınlar.

## Kurulum

[Releases](https://github.com/GokdenizGunay/UdpRadio/releases) sayfasından `UdpRadio.exe` dosyasını indirip çalıştırın. Kurulum gerekmez. Windows 10 ve Windows 11 (64 bit) için.

**SmartScreen:** Exe imzasızdır. "Windows bilgisayarınızı korudu" uyarısı çıkarsa *Ek bilgi › Yine de çalıştır*'a tıklayın.

## Kullanım

- **Bant göstergesi:** Yeşil alan o an dinlenen parça, turuncu çizgiler istasyonlar, kırmızı ibre bulunduğunuz kanaldır. Tıkladığınız yerin kanalına geçilir.
- **Ara** (`F3`): ilk yayını bulunca o kanalda durur. **Tara** (`F2`, `Esc`): taramaya döner. **Dur** (`F4`): dinlemeyi bırakır ve bütün portları kapatır; *Tara* kaldığı yerden sürdürür.
- **İstasyonlar:** Mesaj duyulan kanallar. Tıklayınca o kanala geçilir, yeniden tıklayınca seçim kalkar ve taramaya dönülür. Sağ tık ile taramada susturulur.
- **Mesajlar:** Tıklayınca seçilir, yeniden tıklayınca seçim kalkar. Çift tıklayınca mesajın kanalına geçilir. Seçilenler `Ctrl+C` ile kopyalanır. *Hex* ham baytları gösterir.
- **Yayın:** Bir kanaldayken alttaki kutuya yazıp Enter'a basın.

## Nasıl çalışır, neyi duymaz

- Bant 2048 portluk parçalar halinde taranır, her parçada yaklaşık 0,7 saniye durulur. Tarama başka yerdeyken gönderilen tek seferlik bir mesaj kaçabilir. 2048 porta kadar olan aralıklar kesintisiz dinlenir.
- Bulunan istasyonlar tarama sürerken de açık tutulur.
- Yalnızca bu bilgisayara ulaşan mesajlar duyulur: yayın (broadcast), bilinen multicast kanalları (SSDP, mDNS, LLMNR, WS-Discovery) ve doğrudan bu bilgisayara gönderilenler. Başka iki cihazın kendi arasındaki trafik görünmez.
- Başka bir programın kullandığı portlar, o programın mesajlarını çalmamak için taramada atlanır. Kanala elle geçilirse port paylaşılmaya çalışılır.
- Yayınlar şifresizdir; o portu dinleyen her program alır. Yalnızca IPv4.
- **Güvenlik duvarı:** Windows ilk açılışta izin isterse **özel ağlar** için izin verin, yoksa diğer cihazların mesajları gelmez.

## Derleme

Gereksinim: .NET 10 SDK.

```powershell
.\build.ps1
```

`UdpRadio.exe`, `publish` klasörüne yazılır.

## Lisans

[MIT](LICENSE)
