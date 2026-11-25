//! rp-core — домен и алгоритмы.
//!
//! Правила крейта:
//! * никакого IO, сети, времени и UI — только чистые функции над структурами;
//! * единицы измерения передаются типами, а не комментариями;
//! * граф после загрузки неизменяем, сценарий задаёт фильтры и переопределения.
//!
//! Карта модулей описана в `docs/ARCHITECTURE.md`.

pub mod constraints;
pub mod convoy;
pub mod cost;
pub mod error;
pub mod flow;
pub mod geo;
pub mod model;
pub mod route;
pub mod units;

pub use error::CoreError;
pub use units::{Coords, Kph, Meters, Seconds, VehiclesPerHour};
