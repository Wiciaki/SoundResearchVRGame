# Protokół sesji (lista kontrolna eksperymentatora)

Wersja robocza pod pilotaż (3–5 osób). Czas sesji: ok. 25 min, w tym ok. 10 min kwestionariuszy.

## Przed pierwszą sesją (raz)

- [ ] `.\Tools\New-StudyPlan.ps1 -Participants 30 -Mirror` wygenerował `plan\plan.csv` i pliki `plan\Pxx.json`.
- [ ] Formularze PRE i POST przyjmują odpowiedzi (Google Forms > Odpowiedzi > przełącznik).
- [ ] Arkusz z linkami wstępnie wypełnionymi otwarty na laptopie eksperymentatora (`prefilledLinks`).
- [ ] W zgodzie uzupełnione: czas sesji, administrator danych, kierownik badania, numer zgody komisji.
- [ ] Build na Quest z aktualnego `master`; `meta.json` z próbnego uruchomienia ma `spatializerActive: true`.
- [ ] Głośność systemowa gogli ustawiona na stały poziom (np. 80 %) i zapisana w notatkach badania.
- [ ] Słuchawki douszne lub nauszne (nie głośniki gogli), te same dla wszystkich.
- [ ] Przestrzeń: granica Guardian co najmniej 2 × 2 m, bez przeszkód; uczestnik porusza się drążkiem, obrót fizyczny.

## Przed uczestnikiem

- [ ] Gogle naładowane, podłączone kablem do laptopa, `adb devices` pokazuje urządzenie.
- [ ] `.\Tools\Push-SessionConfig.ps1 -Participant Pxx` (zgodnie z `plan.csv`); skrypt wypisuje wgrany plik, sprawdź `participantId` i `condition`.
- [ ] Link PRE dla Pxx otwarty na tablecie/laptopie.

## Przebieg

1. Powitanie, informacja o badaniu, zgoda (w PRE). Uczestnik wypełnia PRE (ok. 4 min).
2. Test kanałów słuchawkowych: szum osobno w lewym/prawym kanale, min. 4 próby w losowej kolejności, wynik wpisuje eksperymentator w PRE.
3. Założenie gogli, dopasowanie IPD, słuchawki. Start aplikacji.
4. Ekran startowy: uczestnik ustawia głośność szumu (Y głośniej, X ciszej na lewym kontrolerze) tak, aby była wyraźna, ale komfortowa. Potem A.
5. Trening (Lab1): przeszkody częściowo widoczne, wibracja kontrolera po stronie przeszkody. Minimum `minTrainingSeconds` (domyślnie 60 s). Na szachownicy A.
6. Labirynt (Lab2): bez komentarzy eksperymentatora. Obserwuj objawy; przy nudnościach lub zawrotach przerwij natychmiast (zdjęcie gogli; sesja zapisze się jako `completed: false`).
7. Po dojściu do mety i wciśnięciu A aplikacja zamyka się sama.
8. Zdjęcie gogli. Uczestnik wypełnia POST (ok. 6 min) z linku dla Pxx.
9. Podziękowanie, pytania.

## Po uczestniku

- [ ] `.\Tools\Pull-Sessions.ps1` (ściąga wszystkie sesje; nowa powinna mieć `completed: True` i komplet plików: meta, layout, trajectory, events, summary).
- [ ] Notatka w `plan.csv` lub osobnym dzienniku: przerwania, usterki, uwagi uczestnika.
- [ ] Przy powtórce sesji dla tego samego uczestnika: nie zmieniaj `participantId`; analiza bierze ostatnią ukończoną sesję i raportuje liczbę prób.

## Analiza

```powershell
python .\Tools\analyze_sessions.py --sessions .\sessions --plan .\plan\plan.csv --pre .\pre.csv --post .\post.csv --out .\analysis --plots
```

`pre.csv` i `post.csv` to eksporty odpowiedzi z Google Forms (Odpowiedzi > ikona Arkuszy > Plik > Pobierz > CSV).

## Kryteria pilotażu (do oceny po 3–5 osobach)

- czas labiryntu 5–15 min; jeśli ponad 20 min, rozważ skrócenie trasy lub większy `soundMaxDistance`;
- liczba `zone_enter` w labiryncie między 5 a 40; poniżej 5 zadanie za łatwe, powyżej 40 sygnał nieczytelny;
- `routeEfficiency` zwykle 0,3–0,8; wartości bliskie 1 oznaczają, że labirynt nie wymaga nawigacji;
- VRSQ po zadaniu bez skoków powyżej 30 pkt; objawy u więcej niż jednej osoby to sygnał do skrócenia sesji;
- uwagi otwarte o dźwięku (barwa, głośność): jeśli powtarza się "syczy", przetestuj `noiseColor: pink`.
