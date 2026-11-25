//! Маршрут: Dijkstra, A*, k-кратчайшие (Yen).
//!
//! Планируемый API (итерация 2):
//!
//! ```text
//! Route { edges: Vec<EdgeId>, time: Seconds, distance: Meters, legs: Vec<Leg> }
//! shortest_path(graph, scenario, cost) -> Result<Route, CoreError>
//! alternatives(graph, scenario, cost, k) -> Vec<Route>
//! ```
//!
//! Эвристика A* — расстояние по хаверсинусу, делённое на максимальную скорость:
//! она допустима, потому что время не может быть меньше этого значения.
//!
//! Это единственный модуль, где разрешён обход графа в ширину/стоимость;
//! `flow` вызывает его, а не дублирует.
