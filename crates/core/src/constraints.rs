//! Проходимость ребра под сценарий: один предикат, один смысл.
//!
//! Планируемый API (итерация 2):
//!
//! ```text
//! Passability { scenario }
//! Passability::edge(edge) -> Result<(), BlockReason>
//! Passability::capacity(edge) -> VehiclesPerHour
//! BlockReason = Destroyed | HeightLimit | WeightLimit | AccessDenied | TooNarrow
//! ```
//!
//! Высота сравнивается с запасом 0.3 м. Отсутствие `max_height` в OSM —
//! не запрет, а пометка «не подтверждено».
