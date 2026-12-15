# Rozkład dla symulatora MaSzyna (`*.json`)

Przycisk z ikoną pociągu na górnym pasku (albo `sksrj-cli --sim projekt.sksrj katalog [indeks|all]`) zapisuje rozkład jednego pociągu
do pliku JSON. Plik leży tam, gdzie tekstowe rozkłady scenerii: `scenery/<nazwa>.json`, gdzie `<nazwa>` to nazwa podana
w `trainset` (może zawierać podkatalog). Gdy obok leży też `<nazwa>.txt`, symulator czyta JSON.

## Co uzupełnić w projekcie

| Pole | Gdzie | Znaczenie |
|---|---|---|
| Nazwa rozkładu w symulatorze | Pociąg | nazwa pliku; pusta = rodzaj i numer pociągu (`ROJ63215`) |
| Nazwa w W4 scenerii | inspektor posterunku, Posterunki | tekst z `PassengerStopPoint:<nazwa>`; pusta = nazwa posterunku |
| Oznaczenia symulatora | inspektor posterunku, Posterunki | wyposażenie niedrukowane w karcie: `R2`, `@`, `drzwi_centralne=tak`… |

Symulator porównuje nazwy bez względu na polskie znaki, wielkość liter oraz spacje i podkreślenia, więc pole W4 trzeba
wypełnić tylko wtedy, gdy sceneria nazywa posterunek inaczej niż karta. `-` oznacza punkt, który jest tylko w karcie
(np. koniec scenerii bez W4) – symulator go nie zalicza. Nazwa wpisana przy posterunku karty ma pierwszeństwo przed
nazwą ze schematu.

## Budowa pliku

```jsonc
{
  "format": "sksrj-timetable",
  "version": 1,                      // zmienia się tylko przy zmianie niezgodnej wstecz
  "generator": "SKSRJ Timetable generator 1.0.0",
  "train": {
    "name": "ROJ63215", "category": "ROJ", "from": "Kaletnik", "to": "Leosin",
    "brakePercent": 64, "engine": "EN57", "load": 126
  },
  "stations": [                      // w kolejności jazdy, najwyżej 100
    {
      "name": "Brzozowa Wola",       // do pokazania
      "stopPoint": "Brzozowa_Wola",  // do zaliczania (W4)
      "km": 6.87,
      "tracks": 2,                   // 1 = szlak za posterunkiem jednotorowy
      "stop": true,
      "ware": ["po", "ph", "R1"],    // jak drugi wiersz posterunku w rozkładzie tekstowym
      "vmax": 100,                   // największa prędkość na dojeździe do posterunku; brak = jak poprzednio
      "arrival": 499.0,              // minuty od północy; brak przy przejeździe
      "departure": 499.5,
      "top": 149.9, "bottom": 182.85 // wiersz posterunku na pierwszej stronie karty (równe = nie jest drukowany)
    }
  ],
  "card": [                          // strony rysowane jedna pod drugą: karta jako ciągły pas, potem wykaz ostrzeżeń
    {
      "width": 419.53, "height": 473.97,
      "header": 71.5,                // część od góry, która zostaje na miejscu przy przewijaniu
      "ops": []
    }
  ]
}
```

Wymiary są w punktach (1/72 cala), oś Y w dół. Elementy rysunku (`ops`), w kolejności rysowania:

| Element | Pola |
|---|---|
| `["line", x1, y1, x2, y2, grubość, kolor]` | odcinek |
| `["rect", x, y, szerokość, wysokość, kolor]` | wypełniony prostokąt |
| `["polygon", [x, y, x, y, …], kolor]` | wypełniony wielokąt wypukły |
| `["text", x, y, szerokość, rozmiar, styl, tekst, kolor]` | tekst szeryfowy; `y` to linia bazowa, styl: litery `b` (pogrubiony), `i` (kursywa), `t` (godzina „HH:MM”, którą symulator przesuwa razem z rozkładem) |

Kolory (`#RRGGBB`) są takie jak na papierze: czarny nadruk na białej kartce. Symulator zamienia je na ciemną kartkę
z jasnym nadrukiem. `szerokość` tekstu pozwala zmieścić go także inną czcionką niż ta, z którą powstała karta.
