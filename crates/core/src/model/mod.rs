//! Домен: граф дорог, участки, перекрёстки, машина, сценарий.
//!
//! `Node` описывает перекрёсток, `Edge` — направленный участок дороги,
//! `RoadGraph` — неизменяемый граф после загрузки.
//!
//! Статус: объявлены только идентификаторы. Типы `Node`, `Edge`, `RoadGraph`
//! добавляются в итерации 1 вместе со сборщиком графа, чтобы форма данных
//! появилась из реального OSM, а не из догадок.

pub mod scenario;
pub mod vehicle;

/// Идентификатор перекрёстка: индекс в массиве узлов графа.
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash)]
pub struct NodeId(pub u32);

/// Идентификатор участка дороги: индекс в массиве рёбер графа.
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash)]
pub struct EdgeId(pub u32);
