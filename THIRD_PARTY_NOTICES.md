# Сторонні компоненти / Third-party notices

Перевірено 19.12.2026 для musisland 2.0.0 (ORBIT). / Checked on 2026-12-19 for musisland 2.0.0 (ORBIT).

## Входять у програму / Shipped with the app

| Компонент | Версія | Ліцензія | Навіщо |
|---|---|---|---|
| .NET runtime, WPF, Windows Forms | 10 | MIT | основа програми (self-contained) |
| Microsoft.AspNetCore.App (Kestrel) | 10 | MIT | HTTPS-сервер AirBridge |
| NAudio.Wasapi, NAudio.Core | 3.3.0 | MIT | захоплення звуку для еквалайзера, гучність плеєра |
| System.Numerics.Tensors | 9.0.0 | MIT | залежність NAudio |
| Microsoft.ML.OnnxRuntime | 1.32.0 | MIT | запускає моделі розпізнавання тексту |
| PaddleOCR: PP-OCRv5_mobile_det, eslav_PP-OCRv5_mobile_rec (моделі) | v5 | Apache-2.0 | текст зі знімка |
| Inno Setup (runtime інсталятора) | 6 | Inno Setup License (безкоштовно, зокрема для комерційного використання) | інсталятор і оновлення |

Повні тексти: MIT — https://licenses.nuget.org/MIT, Apache-2.0 — https://www.apache.org/licenses/LICENSE-2.0, Inno Setup — https://jrsoftware.org/files/is/license.txt.

## Сервіси й протоколи / Services and protocols

- **lrclib.net:** відкрита база текстів пісень. Надсилаються лише назва, виконавець і тривалість треку.
- **Open-Meteo.com:** погода, дані за ліцензією CC BY 4.0. Безкоштовний доступ лише для некомерційних програм без реклами й підписок. Надсилаються лише місто та його координати.
- **GitHub REST API:** перевірка оновлень у `wintlov/musisland`. Завантажується лише інсталятор з `github.com`.
- **Протокол LocalSend v2:** реалізовано самостійно за публічним описом. Код LocalSend (Apache-2.0) і текст репозиторію протоколу (без ліцензії) не копіювались. Застосунок LocalSend на iPhone встановлює сам користувач.
- **Windows.Media.Ocr, DPAPI, DWM:** системні компоненти Windows, нічого не розповсюджується.

Сторонніх шрифтів, іконок чи зображень немає: значки — системний шрифт Segoe Fluent Icons.
