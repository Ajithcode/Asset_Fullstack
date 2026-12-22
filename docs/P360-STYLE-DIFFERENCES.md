# Asset360 vs People360 UI: differences (measured before the restyle)

"Ours" = computed styles on piq-a360demo at 1366x768 / 1920x1080 before this change (Playwright, 7 pages: dashboard, assets list,
financial, maintenance, inventory, administration, reports). "Ref" = People360 design-system export (tokens + screenshots).
The People360 UI is designed in fixed px (14 px body) and runs at `html { zoom: .94 }` on laptop widths; ours scaled its root
font from 16 px (1366) to 20 px (1920), so every rem size was 25 % larger on full HD.

| Area | Ours (before) | Ref (People360) |
|---|---|---|
| Body font | system stack on `body` (Inter only inside the layout host) | Inter 400/500/600/700 everywhere, base 14 px, antialiased |
| Root / scaling | 16 px at 1366, 20 px at 1920 (all rem text +25 % on HD) | fixed px; `zoom .94` for 921-1600 px wide |
| Page background | `#f5f8fc` | `#f5f5fb` |
| Sidebar | 270 px / 72 px collapsed (rem, 337 px at 1920) | 280 px / 84 px collapsed |
| Nav item text | 13.5 px / 600, 44 px high, radius 12 | 12.4 px, sub-items 12.3 px, radius 10, active = violet gradient + glow |
| Top bar | 64 px, no bottom line | 62 px, translucent card + blur, 1 px bottom border |
| Content area | padding 14 16 0 20, `max-width` 1600 (2000 at HD), centred | padding 18 24 24 28, fluid (no max-width) |
| Page title | 22 px / 800, per-page colours (`#1e1b6b`, `#2a1fa8`, `#1c1442`, `#111827`) | 30 px / 700, letter-spacing -0.4, colour `#12142b`; subtitle 15 px `#3b3f5c`; breadcrumb 14 px |
| KPI tile | 96 px min-height, radius 8-12, padding 8-14, border `#e5e7eb`/`#e8e6f0`, no shadow, 4 different markups | padding 14 12, radius 12, border `#e6e7f0`, shadow `0 1 3 rgba(20,20,60,.04)`, gap 12 |
| KPI icon | 50-52 px square, radius 12, glyph 28-30 px | 42 px square, radius 10, solid fill, white glyph 22 px |
| KPI value / label | 19-22 px / 800 (mixed) / 12.5 px 600 | 23 px / 700, tabular-nums / 12.5 px `#3b3f5c` |
| Tile gap | 12 px in some pages, 14-16 px in others | 12 px everywhere (also below each row) |
| Card | radius 12, padding 14-20, border `#e5e7eb` / `#d4d6da`, shadow none or `rgba(15,23,42,.04)` | radius 12, padding 16, border `#e6e7f0`, shadow `0 1px 3px rgba(20,20,60,.04)` |
| Buttons | 13.5-14 px / 600-700, 38-40 px high, radius 7-8, flat `#4f2bd8`, outline border `#d1d5db`, no shadow | 12.5 px / 600, padding 8 14, radius 8, primary gradient `#6d28d9 -> #7c3aed` + shadow, outline border `#c4b5fd` + violet text |
| Inputs / selects | 13-13.5 px, 36-40 px high, radius 0-8, border `#d6d9e2`/`#d1d5db` | 12.5 px, padding 7 10, radius 7, border `#e6e7f0`, focus: violet border + 2 px soft ring |
| Tables | th 11.5-13 px/600-700, td 12-13.5 px, cell padding 5-12, header `#f5f6fa` | th/td 12.5 px, padding 9 10, header `#fafafe` 600 `#4b4f6b`, row line `#f0f1f6`, hover `#faf8ff` |
| Tabs | text tabs or filled `#4318ff` pills, 12-13.5 px | segmented control: `#f3f3f8` track, radius 8, active = white + violet border |
| Tags / chips | mixed radius 4-20, 11-12 px | pill radius 20, 11 px/500 (chip 11.5/600), semantic pairs (green/red/amber/blue/teal/grey) |
| Modal / drawer | per-module radius, shadow, overlay | modal 640/960 radius 12 padding 22 shadow `0 20 50 rgba(20,20,60,.25)`, drawer 420/640 padding 20, overlay `rgba(15,10,40,.45)` |
| Icons | sidebar 18 px, KPI 28-30 px, buttons 14-18 px (mixed) | sidebar 19 px / sub 16 px, KPI 22 px, buttons 15-16 px |
| Dark mode | own palette | reference dark tokens (`bg oklch(.165 .012 275)`, card `.215`, border `.31`) |

Approach: the shared tokens and rules live in `src/styles/p360.css` (loaded by the shell, so all 14 remotes get them), plus the
shell geometry in `layout.css`, `sidebar-component.scss` and `topbar.scss`. No templates, logic or data change.
