//! Сценарий: что разрушено, где перекрыто, какая загруженность.
//!
//! Планируемый тип (итерация 2):
//!
//! ```text
//! Scenario {
//!     vehicle: Vehicle,
//!     blocked: HashSet<EdgeId>,
//!     capacity: HashMap<EdgeId, VehiclesPerHour>,
//!     load: HashMap<RoadClass, f64>,
//!     origin: Coords,
//!     target: Coords,
//! }
//! ```
//!
//! Инварианты: `load` в диапазоне 0..=1, перекрытие сильнее переопределения
//! ёмкости, `validate()` возвращает `CoreError::InvalidScenario`.
//!
//! Сценарий не копирует и не правит граф: он применяется при запросе.
