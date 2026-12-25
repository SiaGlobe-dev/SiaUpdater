# SiaUpdater

Единое окно обновления программ SiaGlobe: проверяет новую версию, скачивает ZIP, сверяет SHA-256, останавливает программу, заменяет файлы и запускает её снова.

**Основной канал обновлений — GitHub Releases.** Если GitHub недоступен, не содержит подходящего релиза или скачивание не удалось, SiaUpdater автоматически переходит на Sia Store. Тот же принцип действует для обновления самого SiaUpdater.

## Скачать

- [Последний релиз SiaUpdater](https://github.com/SiaGlobe-dev/SiaUpdater/releases/latest)
- [SiaAI-Status — релизы](https://github.com/SiaGlobe-dev/SiaAI-Status/releases/latest)
- [Sia Store](https://siaplc.ru)

В каждом релизе лежат ZIP-архив и `SHA256SUMS.txt`. SiaUpdater проверяет SHA-256 архива до распаковки. Если GitHub-архив не скачался, резервный файл Sia Store обязан совпасть с тем же SHA-256.

## Порядок выбора источника

1. GitHub Releases — последний стабильный релиз программы.
2. Резерв: Sia Store HTTPS.
3. Если сертификат нашего сайта не принят — HTTP по адресу Sia Store и HTTP по его IP.
4. Установка только после проверки SHA-256 и версии exe из архива.

HTTP-резерв используется только как явный резервный адрес Sia Store; произвольные незащищённые ссылки SiaUpdater не принимает.

## Сборка

Проект .NET 10 для Windows (`net10.0-windows`, WinForms). Выпуск в контуре SiaGlobe выполняется через SiaPublish; вручную `dotnet publish` для релиза не используется.
