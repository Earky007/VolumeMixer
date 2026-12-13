# Změny

## V9
- **Oprava: aplikace se po spuštění hned zavřela.** Ukazatele hlasitosti měly obousměrnou vazbu
  na hodnotu, kterou lze jen číst; WPF při zobrazení první karty vyhodil výjimku. Vazba je nyní jednosměrná.
- **Zachytávání chyb:** když aplikace narazí na chybu, ukáže okno s popisem a zapíše podrobnosti do
  `%AppData%\VolumeMixer\crash.log` (místo tichého zavření).

## V8
- **Oprava buildu:** chyba `The name 'Path'/'File'/'Directory' does not exist` v `Settings.cs`
  (WPF projekty nepřidávají `System.IO` automaticky). Přidán chybějící `using`.
- Číslo verze už není v názvu okna ani v názvu `.exe` (soubor je zase `VolumeMixer.exe`).
  Verze je vidět jen malým písmem dole v záložce Nastavení a v názvu balíčku na GitHubu (`VolumeMixer-V8`).
- Přidán tento soubor se změnami.

## V7
- Nová záložka **Nastavení**, každou z funkcí jde vypnout:
  - pamatování přiřazení zařízení k aplikacím,
  - ikona v oznamovací oblasti, zavření do lišty, spouštění s Windows,
  - ukazatele hlasitosti (VU metry),
  - tlačítko „Nastavit jako výchozí“ u zařízení,
  - skrývání aplikací,
  - profily a klávesové zkratky (Ctrl+Alt+1–9, Ctrl+Alt+M = ztlumit mikrofony),
  - okno vždy nahoře.
- Jen jedna spuštěná instance; druhé spuštění otevře okno první.
- Zavedeno číslování verzí.

## V6
- V záložkách Výstupy a Vstupy jsou aplikace nad zařízeními.

## V5
- Ikona aplikace změněna na vinylovou desku.

## V4
- Přidána ikona aplikace (reproduktor).

## V3
- Opraveno přepínání zařízení pro aplikaci (špatný identifikátor rozhraní Windows).
- Červený pruh dole v okně ukazuje důvod, když přepnutí selže.

## V2
- Nový tmavý vzhled: karty, tenké jezdce, ikony aplikací, záložky Výstupy / Vstupy.
- Oprava buildu (`AudioSessionState`).

## V1
- Základ aplikace: seznam aplikací, jezdce hlasitosti, ztlumení, hlavní hlasitost zařízení,
  detekce vstupů (mikrofonů), výběr zařízení pro aplikaci.
- Build `.exe` přes GitHub Actions.
