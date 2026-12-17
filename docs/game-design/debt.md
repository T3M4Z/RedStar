# Technical Debt

[Панель](README.md) · [Задачи](https://github.com/T3M4Z/RedStar/issues?q=is%3Aissue+in%3Atitle+%22Technical+Debt%22) · [#19](https://github.com/T3M4Z/RedStar/issues/19)

| Наблюдение | Доказательство | Дальше |
|---|---|---|
| Целевой CI прошёл | [50006843255](https://github.com/T3M4Z/RedStar/actions/runs/50006843255), 22 целевых, 421 модульный, один пропуск | Не заменяет игровую проверку |
| Полный CI #4 красный | [50006840500](https://github.com/T3M4Z/RedStar/actions/runs/50006840500), 5232 успешных, 7 сбоев, 2 пропуска | Сопоставить со [сборкой без механики](https://github.com/T3M4Z/RedStar/actions/runs/50006355486) |
| Шесть устойчивых совпадений | PrototypesHaveKnownComponents, PreventIconSmoothCacheLeaks, Silly, Cluster, Awesome, UninitializedSaveTest | Разделить по причинам после сверки стеков |
| Седьмой сбой | DummyIconTest.Test в обоих запусках, отдельно проходит. Разные органы, одинаковый путь удаления | Проверить порядок и начальный урон |
| Бриг | [Сводка контрольных прогонов](mechanics/correctional-labor.md) также содержит нестабильный TestSuicideWhileDamaged | Не включать его в семь падений #4 |

По этим признакам регрессия #4 не доказана. Оставить полную проверку включённой. [Нагрузка](https://github.com/T3M4Z/RedStar/issues/20) отдельно от корректности.
