# Statistikat — përkufizimet (Tabela 3 dhe Tabela 4)

> Numërimi (detyra 053o): në aplikacion statistikat janë **Tabela 3 — Çështje aktive** (në skedarin e klientit
> "Tabela 5") dhe **Tabela 4 — Institucionale** (te klienti "Tabela 6"). Struktura e tabelës (titujt e grupuar, kolonat,
> renditja, rreshti "TOTALI") është ajo e skedarit të klientit *Tabelat e statistikave.xlsx*, e njëjtë në ekran, në
> Excel dhe në PDF.

**Për miratim nga klienti.** Ky dokument shpjegon me fjalë të thjeshta si llogaritet çdo shifër e statistikave
vjetore. Çdo përkufizim është shkruar një herë të vetme në sistem (`StatisticsLive.sql` dhe `StatisticsFlags.sql`) dhe
çdo shifër është numri i çështjeve që plotësojnë përkufizimin — prandaj, duke klikuar një shifër, shihen pikërisht ato
çështje.

## Rregulla të përgjithshme

- **Viti** është viti kalendarik sipas orës së Tiranës: nga 1 janari ora 00:00 deri më 31 dhjetor ora 24:00.
  *Shembull:* një çështje e regjistruar më 31.12.2026 në orën 23:30 (ora e Tiranës) llogaritet në vitin 2026, edhe pse
  sipas orës UTC ishte ende 22:30.
- **Në një moment të caktuar, jo "sot".** "E hapur në fund të vitit" do të thotë: e regjistruar para fundit të vitit dhe
  e pambyllur deri atëherë. *Shembull:* një çështje e hapur gjatë 2026 dhe e mbyllur në mars 2027 llogaritet si aktive
  në fund të 2026 — edhe kur raporti i 2026 shihet sot. Për vitin në vazhdim, "fundi i vitit" është momenti i tanishëm.
- **Çdo shkallë është një çështje më vete** (X/1, X/2, …) dhe **gjykata është gjykata e asaj shkalle**: një apel X/2
  numërohet te gjykata e apelit, jo te gjykata e shkallës së parë.
- **Paratë sipas monedhës.** Shumat (dëmi i parandaluar / i shkaktuar) jepen veçmas për çdo monedhë (ALL, EUR, …) dhe
  nuk mblidhen kurrë mes monedhave. Sipërfaqja (m²) jepet në kolonë më vete.
- **Kategoria (Ndjekje / Delegim / Relatim) dhe pezullimi** nuk kanë histori në sistem: për vitin në vazhdim përdoret
  vlera e sotme; për një vit të mbyllur përdoren vlerat e ngrira më 1 janar (shih "Ngrirja e vitit").
- **Deleguar dhe Relatuar janë kolona të veçanta** (kërkesa e klientit, 26.11.2026). Ku skedari i klientit ka një
  kolonë "Delegim/Relatim" (*Përfunduar*, *Pezulluar*, çdo kolonë e *Rezultatit*), tabela ka dy: **Deleguar** (me
  shkronjën e klientit, p.sh. H) dhe **Relatuar** menjëherë pas saj (e njëjta shkronjë me "1", p.sh. H1). Të dyja janë
  në ekran, në Excel, në PDF dhe në fletën *Rezultati*. Edhe vitet e ngrira ndahen, sepse ngrirja ruan veçmas Delegimin
  dhe Relatimin. Kolona "Aktive" (C-(D+E)) dhe totalet nuk ndryshojnë.
- **Avokati** (filtri dhe "Në dorë"): për shifrat e çështjeve të hapura — avokati primar në fund të vitit (sot për vitin
  në vazhdim); për shifrat e çështjeve të mbyllura — avokati primar në momentin e mbylljes.
- **Zyra = zyra pronare e çështjes** (kërkesa për ndryshim 11.12.2026). Filtri "Zyra" dhe ndarja sipas zyrave
  përdorin zyrën që e ka çështjen (`cases.office_id`), jo zyrën e avokatit. Një caktim ndërzyrash (p.sh. një avokat i
  Tiranës në një çështje të Durrësit) nuk e ndryshon zyrën e çështjes. *Shembull:* çështja e Durrësit me avokat nga
  Tirana numërohet te Durrësi.
- **Dy fusha shikimi** (kërkesa për ndryshim 11.12.2026):
  - **Kryetari i një zyre vendore** sheh statistikat dhe raportet VETËM të çështjeve të zyrës së vet. Kur filtron sipas
    një avokati (edhe të një zyre tjetër), sheh shifrat e atij avokati brenda kësaj zyre. Një zyrë tjetër → 403.
  - **Shifrat e plota të një avokati** (në të gjitha zyrat) i shohin vetëm vetë avokati dhe **Kryetari i Zyrës
    Qendrore** (si Monitoruesi, sheh të gjitha zyrat). *Shembull:* avokati i Tiranës me një çështje në Durrës — Kryetari
    i Durrësit, me filtrin e këtij avokati, sheh vetëm çështjen e Durrësit; Kryetari i Zyrës Qendrore i sheh të dyja.
  - Numri i çdo qelize është gjithmonë i barabartë me çështjet që lexuesi hap nga lista e saj (drill-down).

## Rregulla në pritje të konfirmimit (detyra 053o)

Këto rregulla janë **të përkohshme** dhe janë ruajtur si TË DHËNA (skripti 034), jo në kod: kur klienti përgjigjet,
ndryshohet vetëm një rresht i tabelës ose një vlerë e `report_settings`.

| Rregulli | Vlera e tanishme | Ku ruhet | Pyetja |
|---|---|---|---|
| Kolonat e "Rezultati i çështjeve të përfunduara" | Fituar ← FITUAR; F.Pjesër ← PJESËRISHT_FITUAR + PJESËRISHT_HUMBUR; Humbur ← HUMBUR; Pushim gjykimi, Kthim aktesh, Kthim rigj. ← të njëjtët kode; Mos kompetencë ← MOSKOMPETENCË_LËNDORE + MOSKOMPETENCË_TOKËSORE; J.juridik ← JASHTË_JURIDIKSIONIT; **Tjetër** (kolonë e shtuar) ← MOSPRANIM_PADIE + TJETËR. E njëjta kolonë pavarësisht nga pozita e shtetit (paditës / i paditur). **NË PRITJE TË KONFIRMIMIT NGA KLIENTI** | `statistics_result_columns`, `statistics_result_mapping` (pozita: ANY / PLAINTIFF / DEFENDANT) | Q-053o-2: "Në cilën kolonë të tabelës shkojnë rezultatet 'Mospranim padie' dhe 'Tjetër', që tabela juaj nuk i ka? A varet kolona nga fakti nëse shteti është paditës apo i paditur?" |
| Ankimuar / Rekurs | Dy kolona të veçanta, si në tabelë. **NË PRITJE TË KONFIRMIMIT NGA KLIENTI** | `report_settings`: `statistics.appeal_columns` = SPLIT (ose COMBINED) | Q-053o-3a: "'Ankimuar' dhe 'Rekurs' janë dy kolona të veçanta (si në tabelë), apo një masë e vetme?" |
| Qeliza pa grup "Mbartur nga vitet e kaluara ardhur vendimi" (kolonat AJ/AK) | Nuk shfaqet (e njëjta masë është kolona e fundit). **NË PRITJE TË KONFIRMIMIT NGA KLIENTI** | `report_settings`: `statistics.carried_orphan` = HIDE (ose SHOW) | Q-053o-3b: "Qeliza 'Mbartur nga vitet e kaluara ardhur vendimi' pranë formulës, pa titull grupi, është mbetje apo një kolonë më vete?" |
| "Vlera" (M2 \| Monedha) e raportit të çështjeve të mbyllura | Vlera e padisë. **NË PRITJE TË KONFIRMIMIT NGA KLIENTI** | `report_settings`: `reports.closed_value` = CLAIM (ose DECISION) | Q-053o-5: "Në raportin e çështjeve të mbyllura, 'Vlera' (M2 \| Monedha) është vlera e padisë apo vlera sipas vendimit?" |
| "Aktive" e grupit "Lloji i çështjes" | **Lloj çështjeje, jo status:** çështjet që ndiqen nga vetë Avokatura — Totali (C) pa të deleguarat (D) dhe pa të relatuarat (E). Numri është gjithmonë **F = C-(D+E)**, si formula e tabelës, në çdo rresht dhe te TOTALI; përfshin edhe çështjet e mbyllura gjatë vitit (si C). (Rregulluar më 26.11.2026: më parë numëroheshin vetëm të hapurat në fund të vitit, prandaj F nuk përputhej me formulën.) | `StatisticsFlags.sql` (m_aktive_ndjekje) | Q-053o-6 merr përgjigje nga formula e klientit: Total − Deleguar − Relatuar. |

**Shënim për vitet e ngrira para detyrës 053o:** "Ankimuar" përmban edhe rekurset (atëherë ishin një masë) dhe pozita
e shtetit nuk ishte ruajtur (përdoret rreshti ANY i hartës).

**Paratë:** "MONEDHË" është një kolonë për çdo monedhë që ndodhet në vit (ALL, EUR, …): shuma nuk mblidhet kurrë mes
monedhave; rreshti TOTALI jep totalin e secilës monedhë veçmas.

## Tabela 3 — Statistika e çështjeve aktive (sipas gjykatës, me rreshtin "TOTALI")

Tabela më poshtë **gjenerohet nga kodi** (`StatisticsMeasures.cs` — i njëjti burim nga i cili API-ja dhe ekrani marrin
emrat dhe përkufizimet). Mos e ndryshoni me dorë: ndryshoni kodin dhe rigjeneroni
(`UPDATE_DOCS=1 dotnet test --filter StatisticsDefinitionsDocTests`).

<!-- measures:start -->
| Shifra | Përkufizimi | Shembull |
|---|---|---|
| **Mbartur aktive** | Shkallët pa vendim (seancat s'janë zhvilluar, s'ka përfundim) që janë AKTIVE ("në pritje") më 1 janar: të regjistruara para 1 janarit dhe pa vendim të regjistruar deri atëherë. Një shkallë e mbyllur me vendim, edhe pa vendimin e arsyetuar, NUK është "mbartur aktive". | E regjistruar 15.12.2026, pa vendim më 1.1.2027 → mbartur në 2027. |
| **Ardhur gjatë vitit** | Çështjet e regjistruara gjatë vitit. | E regjistruar 05.04.2027 → ardhur në 2027. |
| **Total** | Mbartur aktive + ardhur gjatë vitit. | 3 të mbartura + 1 e ardhur = 4. |
| **Aktive** | Çështjet e hapura në fund të vitit (sot për vitin në vazhdim). | E mbyllur 01.03.2027 → aktive në fund të 2026, jo në 2027. |
| **Deleguar** | Aktive, me kategori Delegim. |  |
| **Relatuar** | Aktive, me kategori Relatim. |  |
| **Aktive në ndjekje** | Lloji i çështjes: çështjet e Totalit (C) që ndiqen nga Avokatura, d.m.th. Totali pa të deleguarat (D) dhe pa të relatuarat (E): F = C-(D+E). Përfshin edhe çështjet e mbyllura gjatë vitit. | C = 3, D = 0, E = 1 → F = 2. |
| **Përfunduar (ndjekur nga ASH)** | Të mbyllura gjatë vitit, jo të deleguara / relatuara. | Mbyllur 10.12.2026 me vendim → përfunduar në 2026. |
| **Përfunduar (deleguar)** | Të mbyllura gjatë vitit, me kategori Delegim. |  |
| **Përfunduar (relatuar)** | Të mbyllura gjatë vitit, me kategori Relatim. |  |
| **Transferuar** | Çështjet ku avokati primar u zëvendësua (transferim) gjatë vitit. | Transferuar 01.02.2027 → 1 në 2027. |
| **Pezulluar (ASH)** | Aktive, të pezulluara, jo të deleguara / relatuara. |  |
| **Pezulluar (deleguar)** | Aktive, të pezulluara, me kategori Delegim. |  |
| **Pezulluar (relatuar)** | Aktive, të pezulluara, me kategori Relatim. |  |
| **Ankimuar / rekursuar** | Të mbyllura gjatë vitit, me vendim të ankimuar ose të rekursuar. |  |
| **Ankimuar** | Të mbyllura gjatë vitit, me vendim të ankimuar (shkalla I). Vitet e ngrira para detyrës 053o kanë këtu edhe rekurset (atëherë ishin një masë). |  |
| **Rekurs** | Të mbyllura gjatë vitit, me vendim të rekursuar (shkalla II). |  |
| **Mbartur në pritje të vendimit të arsyetuar** | Shkallët e mbyllura me vendim pa vendim të arsyetuar para 1 janarit: regjistrohet vendimi (rezultati) dhe shkalla mbyllet; vendimi i arsyetuar nuk kishte ardhur deri më 1 janar dhe plotësohet më vonë. | Mbyllur 10.12.2026, vendimi i arsyetuar ende pa ardhur → 1 në 2027. |
| **Mbartur, ardhur vendimi i arsyetuar** | Të mbyllura para 1 janarit, për të cilat vendimi i arsyetuar erdhi gjatë vitit. | Mbyllur në 2026, vendimi erdhi 20.01.2027 → 1 në 2027. |
| **Dëmi i parandaluar / i shkaktuar (për çdo monedhë, dhe m²)** | Shuma e vlerave të vendimeve të çështjeve të mbyllura gjatë vitit, veçmas për çdo monedhë. | 2.500.000 ALL dhe 1.000 EUR shfaqen në dy kolona, jo si një shumë. |
| **Në dorë** | Për çdo avokat: çështjet aktive në ndjekje (jo të deleguara / relatuara) ku ishte avokat primar në fund të vitit (sot për vitin në vazhdim). |  |
<!-- measures:end -->

**Rezultati** — për çdo rezultat vendimi (Fituar, Humbur, …): sa çështje të mbyllura gjatë vitit me atë rezultat ishin
ndjekur nga ASH dhe sa ishin të deleguara / relatuara.

## Tabela 4 — Çështje institucionale

Të njëjtat shifra, vetëm për çështjet ku institucioni i zgjedhur është palë (e pafshirë) ose është i lidhur me çështjen
(monitorim ose delegim). Kur zgjidhet një **ministri**, numërohen edhe agjencitë e saj të varura drejtpërdrejt
(institucionet që e kanë atë ministri si institucion prind).

## Ngrirja e vitit

Më 1 janar (ora e Tiranës) sistemi ngrin shifrat e vitit që sapo mbaroi: ruhen për çdo çështje të dhënat e nevojshme
(përfshirë kategorinë dhe pezullimin e asaj dite). Që atëherë shifrat e atij viti lexohen nga kjo ngrirje dhe nuk
ndryshojnë, edhe nëse më vonë ndryshon kategoria ose pezullimi i një çështjeje. Një vit i mbyllur pa ngrirje llogaritet
nga të dhënat e sotme dhe shënohet **"jo e ngrirë"**. Administratori mund ta ngrijë përsëri një vit (veprimi
regjistrohet në auditim).

## Pyetje për klientin

- A janë të sakta këto përkufizime dhe emërtime (sipas memos)? (client-q-stat-definitions)
- A duhet që shifrat e publikuara të një viti të mbyllur të mos ndryshojnë kurrë? (client-q-stat-freeze)
- Kush mund të shohë cilat statistika? (Q6)
