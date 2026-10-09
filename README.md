# SoundResearchVRGame (Labirynt)

Aplikacja VR (Unity 6.6, OpenXR + XR Interaction Toolkit, Meta Quest) do badania nawigacji
na podstawie dźwięku. Uczestnik przechodzi pokój treningowy (Lab1, przeszkody częściowo
widoczne), a następnie labirynt właściwy (Lab2), w którym kieruje się wyłącznie słuchem.
Każda przeszkoda emituje przestrzenny biały szum słyszalny od `soundMaxDistance` (cisza)
do `soundMinDistance` (pełna głośność).

## Przebieg sesji

| Etap (`stage`) | Co się dzieje | Przejście dalej |
|---|---|---|
| `intro` | panel powitalny, kalibracja głośności (szum 1,2 m przed uczestnikiem, **Y** głośniej / **X** ciszej na lewym kontrolerze) | przycisk **A** (prawy kontroler) |
| `training` | Lab1, przeszkody częściowo widoczne, wibracja kontrolera po stronie przeszkody przy wejściu w strefę | stanąć na szachownicy i wcisnąć **A** (po `minTrainingSeconds`) |
| `maze` | Lab2, pomiar czasu i dystansu | stanąć na szachownicy i wcisnąć **A** |
| `finished` | zapis `summary.json`, aplikacja się zamyka | |

W edytorze: spacja zamiast A, klawisze `=` i `-` zamiast Y i X.

## Warunki eksperymentu

Warunek jest w całości opisany przez `session_config.json` i kopiowany do `meta.json`,
więc nie trzeba budować osobnych wersji aplikacji.

| Pole | Wartości | Znaczenie |
|---|---|---|
| `sonification` | `continuous`, `pulsed` | szum ciągły (jak w 2023) albo impulsy, których tempo rośnie od `pulseMinHz` przy `soundMaxDistance` do `pulseMaxHz` przy `soundMinDistance` (metafora czujnika parkowania) |
| `spatialize` | `true`, `false` | HRTF przez plugin spatializera (jeśli wybrany w Project Settings > Audio) albo zwykła panorama stereo Unity. `meta.json` ma pole `spatializerActive`, które mówi, czy HRTF faktycznie działało |
| `mazeMirror` | `true`, `false` | lustrzane odbicie całej mapy (lewo/prawo zamienione, trudność identyczna); start gracza też jest odbijany. W analizie: `x' = 2 * mirrorPlaneX - x`, `yaw' = -yaw` |
| `noiseColor` | `white`, `pink` | szum biały (bodziec z 2023) albo różowy (-3 dB/oktawę, mniej syczący) |
| `volumeCalibration`, `startVolume` | | kalibracja przez uczestnika albo stała głośność dla wszystkich |
| `trainingHaptics`, `mazeHaptics` | | wibracja po stronie przeszkody w treningu / w labiryncie (ta druga jako osobny czynnik) |
| `minTrainingSeconds` | sekundy | minimalny czas treningu, wcześniejsze A na szachownicy jest ignorowane i logowane |
| `headPushback` | `true`, `false` | gdy głowa (chodzenie fizyczne, symulator) wejdzie w przeszkodę, cały XR Origin jest odpychany; każde odepchnięcie to zdarzenie `contact` |

Schemat bazowy (jedna próba, porównanie międzyosobowe): `Tools/New-StudyPlan.ps1` losuje
przydział w zrównoważonych blokach (każda komórka raz na blok), zapisuje `plan/plan.csv`
i jeden plik konfiguracyjny na uczestnika.

```powershell
.\Tools\New-StudyPlan.ps1 -Participants 30 -Mirror
```

## Konfiguracja uczestnika (bez rebuildu)

Plik `session_config.json` w `Application.persistentDataPath`. Jeśli go nie ma, aplikacja
tworzy go z wartościami domyślnymi przy pierwszym uruchomieniu.

```json
{
  "participantId": "P007",
  "condition": "pulsed_hrtf_mirror",
  "notes": "",
  "trajectoryHz": 20.0,
  "sonification": "pulsed",
  "spatialize": true,
  "pulseMinHz": 1.5,
  "pulseMaxHz": 8.0,
  "noiseColor": "white",
  "noiseSeed": 12345,
  "noiseAmplitude": 0.5,
  "randomizeNoisePhase": true,
  "soundMinDistance": 1.2,
  "soundMaxDistance": 2.5,
  "mazeMirror": true,
  "volumeCalibration": true,
  "startVolume": 0.7,
  "trainingHaptics": true,
  "mazeHaptics": false,
  "minTrainingSeconds": 60.0,
  "headPushback": true
}
```

Ścieżka na Quest: `/sdcard/Android/data/com.DefaultCompany.VRTemplate/files/`.

Wgranie konfiguracji i pobranie sesji (PowerShell, adb wykrywany automatycznie):

```powershell
.\Tools\Push-SessionConfig.ps1 -Participant P07
```

```powershell
.\Tools\Pull-Sessions.ps1
```

W edytorze / na PC `persistentDataPath` to `%USERPROFILE%\AppData\LocalLow\DefaultCompany\Labirynt`.
Foldery `plan/` i `sessions/` są w `.gitignore` (dane osobowe).

Przed sesją: głośność systemowa gogli zawsze na tym samym poziomie (np. 80 %), resztę
ustawia kalibracja w aplikacji, a wynik trafia do `summary.json` (`listenerVolume`).

## Format danych

Każda sesja trafia do `sessions/<participantId>_<yyyyMMdd_HHmmss>/`. Czas `t_s` to sekundy
od startu aplikacji (zegar monotoniczny). Kąty w stopniach, odległości w metrach,
separator dziesiętny: kropka.

### meta.json (zapisywany na starcie)

Identyfikator, warunek, wersja builda i Unity, model gogli, runtime XR, nazwa pluginu
spatializera (pusta = brak HRTF), `spatializerActive`, częstotliwość próbkowania audio,
wszystkie pola warunku z `session_config.json`. Pozwala po fakcie sprawdzić, w jakich
warunkach powstały dane.

### trajectory.csv (`trajectoryHz`, domyślnie 20 Hz)

| kolumna | opis |
|---|---|
| `t_s`, `stage` | czas, etap |
| `head_x/y/z` | pozycja kamery (głowy) |
| `head_yaw/pitch/roll_deg` | orientacja głowy, zakres -180..180 |
| `body_x/y/z` | pozycja CharacterControllera |
| `nearest_source` | nazwa najbliższej przeszkody dźwiękowej |
| `nearest_dist_m` | odległość do jej fizycznego collidera |
| `nearest_azimuth_deg` | kąt względem kierunku patrzenia, ujemny = lewo |
| `sources_inside` | liczba przeszkód w strefie `soundMinDistance` |

### events.csv

Kolumny: `t_s, stage, event, subject, value, x, y, z, detail`.

| `event` | znaczenie | `subject` / `value` / `detail` |
|---|---|---|
| `session_start` | start aplikacji | participantId / / condition |
| `maze_mirror` | mapa odbita lustrzanie | / x płaszczyzny odbicia |
| `calibration_start`, `volume_change`, `calibration_end` | kalibracja głośności | `up`/`down` / głośność 0.2–1 / liczba zmian |
| `volume_fixed` | kalibracja wyłączona, stała głośność | / głośność |
| `stage_change` | zmiana etapu | nowy etap / / poprzedni etap |
| `confirm_press` | naciśnięcie A | `on_finish` lub `off_finish` |
| `confirm_ignored` | A na szachownicy przed `minTrainingSeconds` | `training_too_short` / czas treningu |
| `finish_enter`, `finish_exit` | wejście/zejście z pola mety | |
| `zone_enter` | wejście w strefę `soundMinDistance` przeszkody | nazwa / azymut / `left`, `right`, `center` |
| `zone_exit` | wyjście poza `soundMaxDistance` (histereza) | nazwa |
| `contact` | zderzenie CharacterControllera (drążek) albo odepchnięcie głowy od przeszkody | nazwa collidera / azymut |
| `session_end`, `session_abort` | koniec normalny / przerwanie | |

`zone_enter` to miara "jak blisko podszedł", `contact` to realne uderzenie. Dawny
"licznik kolizji" odpowiada liczbie `zone_enter` w etapie `maze`. Uwaga: wersja z 2023
mierzyła odległość do powiększonego triggera (3,4 m zamiast 2 m), więc jej "kolizje"
wypadały ok. 0,7 m dalej od ściany niż obecne.

### summary.json (zapisywany na końcu)

`completed`, czas treningu, czas i dystans etapu `maze`, dystans całej sesji, liczba
`zone_enter` (łącznie i z podziałem na strony), liczba `contact`, końcowa głośność,
`mirrorPlaneX`, warunek. Przy przerwaniu sesji (`completed: false`) pola czasu i dystansu
są puste, ale CSV zostają kompletne do ostatniej sekundy.

## Audio

Szum (biały albo różowy, `noiseColor`) jest generowany proceduralnie (`WhiteNoiseClip`)
z deterministycznym seedem i przenikaniem 50 ms na styku pętli, więc pętla nie ma słyszalnego
styku, a każdy uczestnik słyszy ten sam sygnał.

Każda przeszkoda ma własny emiter na wysokości uszu, przesuwany co klatkę do najbliższego
punktu fizycznego collidera. Długa ściana brzmi tak samo głośno na całej długości, walec
słychać od powierzchni, nie od osi, a tłumienie zależy od realnej poziomej odległości do
przeszkody (wcześniej do jej środka plus 1,4 m różnicy wysokości do podłogi). Przy
`spatialize = true` wystarczy wybrać plugin w *Project Settings > Audio > Spatializer
Plugin* (Meta XR Audio SDK albo Steam Audio), żeby włączyć HRTF. Bez pluginu Unity
stosuje tylko panoramę stereo i tłumienie odległością, co `meta.json` odnotowuje
(`spatializerActive: false`).

## Build na Quest

Projekt celuje w Androida (pakiet `com.DefaultCompany.VRTemplate`). W Unity Hub przy
wersji 6000.6.0f1 musi być zainstalowany moduł *Android Build Support* z OpenJDK i SDK/NDK;
bez niego nie da się zrobić builda na gogle.

## Skrypty

| plik | rola |
|---|---|
| `Assets/SimpleCapsuleWithStickMovement.cs` | przebieg sesji, etapy, przycisk A, czas i dystans, odbicie mapy, start kalibracji |
| `Assets/CollisionSound.cs` | źródła dźwięku labiryntu, sonifikacja ciągła/impulsowa, strefy, haptyka, najbliższa przeszkoda |
| `Assets/GyroscopeDataReader.cs` | rejestruje transform kamery jako głowę |
| `Assets/Research/ResearchLogger.cs` | strumieniowy zapis CSV/JSON |
| `Assets/Research/PhysicalContactLogger.cs` | fizyczne kontakty (dodawany automatycznie) |
| `Assets/Research/SessionConfig.cs` | konfiguracja i warunki z pliku |
| `Assets/Research/VolumeCalibration.cs` | kalibracja głośności na ekranie startowym |
| `Assets/Research/MazeMirror.cs` | lustrzane odbicie mapy |
| `Assets/Research/HapticCue.cs` | wibracja kontrolera po stronie przeszkody |
| `Assets/Research/HeadCollisionPushback.cs` | nie pozwala głowie wejść w przeszkodę (chodzenie fizyczne, symulator) |
| `Assets/Research/WhiteNoiseClip.cs` | generator szumu |
| `Tools/New-StudyPlan.ps1` | zrównoważony przydział warunków + pliki konfiguracyjne |
| `Tools/Push-SessionConfig.ps1`, `Tools/Pull-Sessions.ps1` | adb: wgranie konfiguracji, pobranie sesji |
