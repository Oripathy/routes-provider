//! Единицы измерения и координаты.
//!
//! Смысл модуля — не дать перепутать метры с секундами и километрами в час.
//! Каждая величина создаётся только через проверяющий конструктор.

use std::fmt;

/// Почему значение нельзя использовать как единицу.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum UnitError {
    /// `NaN` или бесконечность.
    NotFinite,
    /// Отрицательная длина, время или скорость.
    Negative,
    /// Координата вне допустимого диапазона.
    OutOfRange,
}

impl fmt::Display for UnitError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::NotFinite => f.write_str("значение должно быть конечным числом"),
            Self::Negative => f.write_str("значение не может быть отрицательным"),
            Self::OutOfRange => f.write_str("координата вне допустимого диапазона"),
        }
    }
}

impl std::error::Error for UnitError {}

fn non_negative(value: f64) -> Result<f64, UnitError> {
    if !value.is_finite() {
        return Err(UnitError::NotFinite);
    }
    if value < 0.0 {
        return Err(UnitError::Negative);
    }
    Ok(value)
}

/// Длина в метрах.
#[derive(Debug, Clone, Copy, PartialEq, PartialOrd)]
pub struct Meters(f64);

impl Meters {
    /// Создаёт длину, отклоняя `NaN`, бесконечность и отрицательные значения.
    pub fn new(value: f64) -> Result<Self, UnitError> {
        Ok(Self(non_negative(value)?))
    }

    /// Ноль метров.
    pub const ZERO: Self = Self(0.0);

    /// Значение в метрах.
    pub fn get(self) -> f64 {
        self.0
    }

    /// Значение в километрах.
    pub fn km(self) -> f64 {
        self.0 / 1000.0
    }
}

impl std::ops::Add for Meters {
    type Output = Self;

    fn add(self, rhs: Self) -> Self::Output {
        Self(self.0 + rhs.0)
    }
}

/// Время в секундах.
#[derive(Debug, Clone, Copy, PartialEq, PartialOrd)]
pub struct Seconds(f64);

impl Seconds {
    /// Создаёт время, отклоняя `NaN`, бесконечность и отрицательные значения.
    pub fn new(value: f64) -> Result<Self, UnitError> {
        Ok(Self(non_negative(value)?))
    }

    /// Ноль секунд.
    pub const ZERO: Self = Self(0.0);

    /// Значение в секундах.
    pub fn get(self) -> f64 {
        self.0
    }

    /// Значение в минутах.
    pub fn minutes(self) -> f64 {
        self.0 / 60.0
    }
}

impl std::ops::Add for Seconds {
    type Output = Self;

    fn add(self, rhs: Self) -> Self::Output {
        Self(self.0 + rhs.0)
    }
}

/// Скорость в километрах в час.
#[derive(Debug, Clone, Copy, PartialEq, PartialOrd)]
pub struct Kph(f64);

impl Kph {
    /// Создаёт скорость, отклоняя `NaN`, бесконечность и отрицательные значения.
    pub fn new(value: f64) -> Result<Self, UnitError> {
        Ok(Self(non_negative(value)?))
    }

    /// Значение в км/ч.
    pub fn get(self) -> f64 {
        self.0
    }

    /// Переводит в метры в секунду.
    pub fn mps(self) -> f64 {
        self.0 / 3.6
    }
}

/// Интенсивность движения: автомобилей в час.
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord)]
pub struct VehiclesPerHour(u32);

impl VehiclesPerHour {
    /// Создаёт интенсивность.
    pub const fn new(value: u32) -> Self {
        Self(value)
    }

    /// Значение в авт/ч.
    pub const fn get(self) -> u32 {
        self.0
    }
}

/// Географическая точка WGS84.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct Coords {
    /// Широта, градусы.
    pub lat: f64,
    /// Долгота, градусы.
    pub lon: f64,
}

impl Coords {
    /// Создаёт точку, проверяя диапазоны широты и долготы.
    pub fn new(lat: f64, lon: f64) -> Result<Self, UnitError> {
        if !lat.is_finite() || !lon.is_finite() {
            return Err(UnitError::NotFinite);
        }
        if !(-90.0..=90.0).contains(&lat) || !(-180.0..=180.0).contains(&lon) {
            return Err(UnitError::OutOfRange);
        }
        Ok(Self { lat, lon })
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn rejects_non_finite_meters() {
        assert_eq!(Meters::new(f64::NAN), Err(UnitError::NotFinite));
        assert_eq!(Meters::new(f64::INFINITY), Err(UnitError::NotFinite));
    }

    #[test]
    fn rejects_negative_time() {
        assert_eq!(Seconds::new(-1.0), Err(UnitError::Negative));
    }

    #[test]
    fn keeps_valid_values() {
        assert_eq!(Meters::new(1500.0).unwrap().km(), 1.5);
        assert_eq!(Seconds::new(120.0).unwrap().minutes(), 2.0);
        assert_eq!(Kph::new(36.0).unwrap().mps(), 10.0);
        assert_eq!(VehiclesPerHour::new(600).get(), 600);
    }

    #[test]
    fn adds_meters_and_seconds() {
        let total = Meters::new(300.0).unwrap() + Meters::new(700.0).unwrap();
        assert_eq!(total.km(), 1.0);
        let time = Seconds::new(30.0).unwrap() + Seconds::new(90.0).unwrap();
        assert_eq!(time.minutes(), 2.0);
    }

    #[test]
    fn validates_coords_range() {
        assert!(Coords::new(56.01, 92.85).is_ok());
        assert_eq!(Coords::new(91.0, 0.0), Err(UnitError::OutOfRange));
        assert_eq!(Coords::new(0.0, -181.0), Err(UnitError::OutOfRange));
        assert_eq!(Coords::new(f64::NAN, 0.0), Err(UnitError::NotFinite));
    }
}
