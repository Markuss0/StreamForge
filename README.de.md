# StreamForge — YouTube Downloader für Windows

![StreamForge — YouTube Downloader für Windows, öffentliche Beta](docs/streamforge-banner.svg)

StreamForge speichert YouTube-Videos als MP4 und extrahiert Audio als MP3 oder im ursprünglichen Format. Die native Windows-Oberfläche bietet Qualitätsauswahl, eine Download-Warteschlange und gut erkennbare Status- und Fehlermeldungen.

**Öffentliche Beta: 1.1.0-beta.2** · Windows 10/11 x64 · .NET Framework 4.8

[Beta herunterladen](https://github.com/Markuss0/StreamForge/releases) · [English documentation](README.md)

1. `StreamForge.exe` aus dem Release **1.1.0-beta.2** herunterladen und starten.
2. Beim ersten Start werden etwa **180 MiB** an festgelegten Werkzeug-Versionen heruntergeladen und per SHA-256 geprüft. Installiert belegen die Werkzeuge etwa **330 MiB**.
3. Einen YouTube-Link einfügen und **Analyze link** wählen. Auch Links ohne `https://` werden erkannt.
4. Format, Qualität und Zielordner wählen, dann **Add & download** anklicken.

Oberfläche, Ordnerauswahl, Text-Kontextmenüs und Zahlenformatierung sind unabhängig von der Windows-Sprache auf Englisch. Videotitel und Ordnernamen bleiben unverändert. Administratorrechte, Android-Emulator und Python sind zum Benutzen nicht erforderlich. Werkzeuge und Einstellungen liegen unter `%LOCALAPPDATA%\StreamForge`; Videos werden standardmäßig unter `Videos\StreamForge` gespeichert.

Die Beta unterstützt einzelne Videos. Playlists, eingebauter Browser/Player, Anmeldung und Cookie-Import sind nicht enthalten. Die Unterstützung einzelner YouTube-Links kann sich durch Änderungen am Dienst ändern. Der vollständige Ablauf für Pause/Fortsetzen und die interaktive Oberfläche sind noch nicht umfassend getestet; Details stehen in den [Testhinweisen](docs/testing.md).

StreamForge ist unabhängig und wird weder von YouTube noch von Google betrieben oder unterstützt. Bitte nur Inhalte speichern, für die du die nötige Berechtigung hast.

Der eigene Programmcode steht unter der [MIT-Lizenz](LICENSE). Für yt-dlp, FFmpeg und Deno gelten [gesonderte Lizenzen](THIRD_PARTY_NOTICES.md).
