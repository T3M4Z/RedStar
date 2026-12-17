# Technical Debt

[Панель](README.md) · [Задачи](https://github.com/T3M4Z/RedStar/issues?q=is%3Aissue+in%3Atitle+%22Technical+Debt%22) · [#19](https://github.com/T3M4Z/RedStar/issues/19)

| Наблюдение | Доказательство | Дальше |
|---|---|---|
| Целевой CI | [Целевой CI](https://github.com/T3M4Z/RedStar/actions/runs/50059977328) · 16519835 · DebugOpt без ошибок, 749 предупреждений, 29/29 интеграционных, 421 модульный, один пропуск. | [PR #46](https://github.com/T3M4Z/RedStar/pull/46) · 213821bc · [CI](https://github.com/T3M4Z/RedStar/actions/runs/50062161419) · 36/36 целевых, 421 модульный, один пропуск. |
| Полный CI | [Полный CI #4](https://github.com/T3M4Z/RedStar/actions/runs/50059981582) · 5239 прошли, 7 упали, 2 пропущены. Шесть стеков совпадают с [контролем](https://github.com/T3M4Z/RedStar/actions/runs/50006355486). Седьмой сбой TestSuicideWhileDamaged встречался [без симбиоза](https://github.com/T3M4Z/RedStar/actions/runs/50008365839/job/154151399504). Тождество причин не установлено. | Не отключать общие проверки |
| Шесть совпадений по XML | PrototypesHaveKnownComponents (type), IconSmoothTest.ValidateCache, отсутствие Surgeon на Silly, Cluster и Awesome, GrowingVat получает ActiveGrowingVat | Сравнивать стек внутри failure, имя внешнего test-case может отличаться |
| Седьмой сбой меняется | [c5f3d26f](https://github.com/T3M4Z/RedStar/actions/runs/50055434498) и контроль давали DummyIconTest при RemoveOrgan → AttachToGridOrMap (почки и сердце). В 16519835 упал TestSuicideWhileDamaged на IsDead, строка 135 | Оба прошли в локальной паре на 213821bc. У прерванного контроля нет полного XML |
| Бриг | [Сводка контрольных прогонов](mechanics/correctional-labor.md) также содержит нестабильный TestSuicideWhileDamaged | В 16519835 входит в семь падений #4 |

По этим признакам регрессия #4 не доказана. Оставить полную проверку включённой. [Нагрузка](https://github.com/T3M4Z/RedStar/issues/20) отдельно от корректности.
