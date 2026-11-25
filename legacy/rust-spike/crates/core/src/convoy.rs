//! Колонна: время прохождения и узкие места.
//!
//! Планируемый API (итерация 4):
//!
//! ```text
//! ConvoyTimeline { arrival, legs, bottleneck: Option<Bottleneck> }
//! Bottleneck { edge, capacity, clearance }
//! estimate(route, vehicle, cost) -> ConvoyTimeline
//! ```
//!
//! `arrival = сумма времён рёбер + (count - 1) * headway + очереди`,
//! очередь на ребре = `max(0, count / capacity - время проезда)`,
//! узкое место — минимум ёмкости по маршруту.
