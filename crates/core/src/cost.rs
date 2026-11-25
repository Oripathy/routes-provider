//! Вес ребра: единственная формула времени.
//!
//! Планируемый API (итерация 2):
//!
//! ```text
//! CostModel { v_vehicle, signal_delay, turn: TurnPenalties }
//! CostModel::edge_time(edge, load) -> Seconds
//! CostModel::turn_time(from, to) -> Seconds
//! ```
//!
//! `edge_time = length / effective_speed + signal + turn`,
//! `effective_speed = min(speed_limit, v_vehicle) * (1 - 0.6 * load)`.
//!
//! Коэффициенты вынесены в конфиг и показываются в интерфейсе: это допущения,
//! а не измеренные величины.
