# AMZ_Music_BitPerfect

**Amazon Music bit-perfect en Windows.** Ajusta tu DAC USB a la frecuencia de cada canción, hace que suene la mejor versión disponible y comprueba que las muestras llegan intactas al DAC.

*[English below](#english)*

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/capturas/panel-oscuro.png">
  <img src="docs/capturas/panel-claro.png" alt="Panel de AMZ_Music_BitPerfect junto al reloj" width="380">
</picture>

> Proyecto independiente, sin relación con Amazon. «Amazon Music» es una marca de Amazon.com, Inc. o sus filiales.

## El problema

La app de Amazon Music para Windows tiene dos problemas para escuchar en alta resolución:

- **Remuestreo.** En modo compartido, Windows remuestrea todo a la frecuencia fija del dispositivo, por ejemplo 48 kHz. Una canción de 16/44,1 o de 24/96 no llega al DAC tal cual.
- **Peor versión.** Amazon elige la calidad de cada canción según la frecuencia que tiene el DAC en ese momento. Con el DAC a 44,1 kHz, una canción que existe en 24/96 se descarga en 16/44,1.

El modo exclusivo de Amazon no lo resuelve: Amazon lo abandona al primer cambio de frecuencia.

## Qué hace

- **Frecuencia por canción.** Pone el DAC a la frecuencia de lo que suena, de 44,1 a 192 kHz, en el modo compartido normal de Windows. No instala drivers.
- **Mejor versión.** Si Amazon preparó una canción peor de lo que existe, la recarga en silencio con el DAC al máximo. Pasa al elegir música mientras suena otra a menor frecuencia. Hay 1–2 s de silencio y después la canción empieza en su mejor versión.
- **Pausa.** Deja el DAC a su máximo, para que lo siguiente que elijas se prepare directamente en la mejor calidad.
- **Verificación.** Mira lo que llega al DAC y comprueba que cada muestra cae exactamente en la rejilla de 16 o 24 bit. El icono es verde si se comprueba el bit-perfect, ámbar si no se puede comprobar y rojo si el audio llega alterado. Si un ecualizador compatible procesa el DAC, el icono es azul: el audio cambia a propósito y la app comprueba que no haya remuestreo.
- Compatible con EasyEqualizerjk.
- **Avisos con botón para resolverlos:**
  - volumen de Amazon o de Windows por debajo del 100 %;
  - Amazon sonando por otra salida;
  - otras apps sonando por el DAC;
  - modo exclusivo activado;
  - DAC desconectado;
  - servicio de audio de Windows bloqueado.
- **Panel junto al reloj.** Muestra la canción, la calidad, el formato del DAC, la verificación y las últimas canciones. Hay un asistente para la primera configuración y la opción de iniciar con Windows.
- **En español y en inglés.** Usa el idioma de Windows: español si Windows está en cualquier variante de español, inglés en cualquier otro caso. Se puede cambiar en Ajustes > Idioma.

## Requisitos

- Windows 11 de 64 bits. Windows 10 no está probado.
- La app de Amazon Music para Windows (probada con la 9.5.2) y una suscripción con calidad HD / Ultra HD.
- Un DAC USB. Probada con un OPPO HA-1 y un DAC Chord.
- En Amazon Music, el **modo exclusivo desactivado**.

## Instalación

1. Descarga `AMZ_Music_BitPerfect.exe` de la [última versión](../../releases/latest).
2. Guárdalo en una carpeta, por ejemplo `C:\Apps\AMZ_Music_BitPerfect\`, y ábrelo. No hay que instalar nada: es un único archivo de unos 78 MB que lleva .NET dentro. La primera vez tarda unos segundos en arrancar.
3. El .exe no está firmado, así que Windows puede mostrar «Windows protegió su PC». Pulsa «Más información» y después «Ejecutar de todas formas».
4. El asistente te pide tres cosas: el DAC, dónde van los sonidos de Windows y si quieres que arranque con Windows.

> **Baja el volumen del amplificador o de los auriculares antes de usar los botones «Subir al 100 %».** Para que el audio sea bit-perfect, el volumen de Windows y el de Amazon deben estar al 100 %. El volumen se ajusta en el DAC o en el amplificador.

Para actualizar: cierra la app (clic derecho en el icono, «Salir») y sustituye el .exe por el nuevo.

## Qué cambia en tu sistema

- La salida de Amazon Music queda fijada en el DAC. Es el ajuste por aplicación de Windows: Configuración > Sistema > Sonido > Mezclador de volumen.
- El formato del DAC en modo compartido, el mismo que aparece en las propiedades avanzadas del dispositivo. Al cerrar la app, el DAC queda en su máximo.
- Opcionalmente, el dispositivo de salida predeterminado de Windows y el inicio con Windows (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`).
- Ajustes en `%APPDATA%\AMZ_Music_BitPerfect\` y registro de actividad en `%LOCALAPPDATA%\AMZ_Music_BitPerfect\registro\`.
- **No se conecta a internet.** Solo lee el log local de Amazon Music. El audio que analiza no se guarda: solo se cuentan las muestras en memoria.

## Cómo funciona

- **Log de Amazon.** Lee el log local de Amazon Music (`AmazonMusic.log`). Ahí Amazon anota cada canción, la calidad que suena, la mejor disponible y la capacidad que ve en el DAC.
- **Formato del DAC.** Lo cambia con las interfaces de audio de Windows. Algunas no están documentadas: son las que usa el propio panel de Sonido.
- **Recarga.** Silencia la sesión de audio de Amazon y le envía «anterior» y «siguiente» con las teclas multimedia de Windows.
- **Verificación.** Usa una captura *loopback* de WASAPI.


## Limitaciones

- Depende del formato del log de Amazon Music y de interfaces no documentadas de Windows. Una actualización de cualquiera de los dos puede romperla.
- Solo estéreo. Sin probar todavía:
  - Dolby Atmos / 360;
  - pistas a 88,2 y 176,4 kHz;
  - un DAC con un máximo inferior a 192 kHz;
  - la suspensión del PC.
- La recarga provoca 1–2 s de silencio. Se puede desactivar en Ajustes; entonces la app mantiene el bit-perfect de lo que suena, aunque no siempre sea la mejor versión.

## Compilar

Hace falta el SDK de .NET 10.

```powershell
dotnet test
.\publicar.ps1
```

`publicar.ps1` pasa las pruebas y deja `publish\AMZ_Music_BitPerfect.exe`.

## Licencia

[MIT](LICENSE). Se ofrece tal cual, sin garantía.

---

## English

**Bit-perfect Amazon Music on Windows.** AMZ_Music_BitPerfect is a tray app that:

- switches your USB DAC to each track's sample rate;
- makes sure the best available version plays;
- checks that the samples reach the DAC untouched.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/capturas/panel-dark.png">
  <img src="docs/capturas/panel-light.png" alt="AMZ_Music_BitPerfect panel next to the clock" width="380">
</picture>

> Independent project, not affiliated with Amazon. "Amazon Music" is a trademark of Amazon.com, Inc. or its affiliates.

**The problem.** The Amazon Music app for Windows has two issues for hi-res listening:

- **Resampling.** In shared mode, Windows resamples everything to the device's fixed rate.
- **Worse version.** Amazon picks each track's quality from the rate the DAC has at that moment. With the DAC at 44.1 kHz, a 24/96 track is streamed as 16/44.1.

Amazon's exclusive mode doesn't help: Amazon drops it at the first rate change.

**What it does:**

- **Per-track rate.** Sets the DAC to the rate of what plays (44.1 to 192 kHz) in Windows' normal shared mode, with no drivers.
- **Best version.** When Amazon prepared a track below its best version, it reloads it silently with the DAC at its maximum. You get 1–2 s of silence, then the track starts in its best version.
- **Pause.** Keeps the DAC at its maximum while paused.
- **Verification.** Captures what reaches the DAC and checks every sample sits exactly on the 16 or 24-bit grid: green means bit-perfect, amber means it can't be checked, red means altered. Blue means a compatible equalizer processes the DAC: the audio changes on purpose and the app checks there is no resampling.
- Compatible with EasyEqualizerjk.
- **Warnings with fixes.** Covers volume below 100 %, Amazon on another output, other apps on the DAC and exclusive mode.
- **English and Spanish.** It follows the Windows language: Spanish if Windows is in any variety of Spanish, English for any other language. It can be changed in Settings > Language.

**Requirements:**

- Windows 11 x64 (Windows 10 untested).
- Amazon Music for Windows (tested with 9.5.2), with an HD / Ultra HD subscription.
- A USB DAC (tested with an OPPO HA-1 and a Chord DAC).
- Amazon's exclusive mode turned off.

**Install:**

1. Download `AMZ_Music_BitPerfect.exe` from the [latest release](../../releases/latest).
2. Put it in a folder and run it. It is a single self-contained file of about 78 MB; .NET is included.
3. The exe is not signed, so Windows SmartScreen may warn you: choose "More info", then "Run anyway".
4. A wizard asks for your DAC, the output for Windows sounds and whether to start with Windows.

**Lower your amplifier volume before using the "Raise to 100%" buttons.** Bit-perfect needs Windows and Amazon at 100 %; set the volume on the DAC or amplifier.

**What it changes on your system:**

- Amazon's per-app output, fixed on the DAC.
- The DAC's shared-mode format (left at its maximum on exit).
- Optionally, the default output device and start with Windows (HKCU Run key).
- Settings in `%APPDATA%\AMZ_Music_BitPerfect\` and an activity log in `%LOCALAPPDATA%\AMZ_Music_BitPerfect\registro\`.

It never connects to the internet. It only reads Amazon Music's local log, and the audio it checks is counted in memory, never stored.

**How it works:**

- **Amazon's log.** Reads the local `AmazonMusic.log`, where Amazon logs each track, its quality, the best available version and the capability it sees on the DAC.
- **DAC format.** Changes it through Windows audio interfaces, some of them undocumented (the ones the Sound control panel itself uses).
- **Reload.** Mutes Amazon's audio session and sends previous/next media keys.
- **Verification.** Uses a WASAPI loopback capture.

**Limitations:**

- It depends on Amazon Music's log format and on undocumented Windows interfaces; an update to either may break it.
- Stereo only. Not yet tested:
  - Dolby Atmos / 360;
  - 88.2 and 176.4 kHz tracks;
  - DACs with a maximum below 192 kHz;
  - PC sleep.

**Build:**

1. Install the .NET 10 SDK.
2. Run `.\publicar.ps1`. It runs the tests and builds `publish\AMZ_Music_BitPerfect.exe`.

**License:** [MIT](LICENSE), provided as is, without warranty.
