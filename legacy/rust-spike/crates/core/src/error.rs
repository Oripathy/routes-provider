//! Ошибки ядра. Внешние тексты для пользователя формирует `rp-app`.

use std::fmt;

use crate::units::{Coords, UnitError};

/// Всё, что может пойти не так при расчёте.
#[derive(Debug, Clone, PartialEq)]
pub enum CoreError {
    /// Граф не загружен или пуст.
    EmptyGraph,
    /// Между точками нет проходимого маршрута.
    NoPath { from: Coords, to: Coords },
    /// Сценарий не прошёл валидацию.
    InvalidScenario(String),
    /// Некорректная единица измерения.
    Unit(UnitError),
}

impl fmt::Display for CoreError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::EmptyGraph => f.write_str("граф дорог пуст"),
            Self::NoPath { from, to } => write!(
                f,
                "нет проходимого маршрута из ({:.5}, {:.5}) в ({:.5}, {:.5})",
                from.lat, from.lon, to.lat, to.lon
            ),
            Self::InvalidScenario(reason) => write!(f, "некорректный сценарий: {reason}"),
            Self::Unit(err) => write!(f, "{err}"),
        }
    }
}

impl std::error::Error for CoreError {}

impl From<UnitError> for CoreError {
    fn from(value: UnitError) -> Self {
        Self::Unit(value)
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn no_path_message_mentions_both_points() {
        let err = CoreError::NoPath {
            from: Coords::new(56.0, 92.0).unwrap(),
            to: Coords::new(56.1, 92.1).unwrap(),
        };
        let text = err.to_string();
        assert!(text.contains("56.00000"));
        assert!(text.contains("92.10000"));
    }

    #[test]
    fn unit_error_converts() {
        let err: CoreError = UnitError::Negative.into();
        assert_eq!(err.to_string(), "значение не может быть отрицательным");
    }
}
