//! rp-build-graph — сборка графа дорог из `.osm.pbf`.
//!
//! Статус: каркас (итерация 1). Разбор PBF, тегов и сборка смежности
//! появятся вместе с фикстурой из трёх узлов и двух путей.
//!
//! Интерфейс: `rp-build-graph --pbf region.osm.pbf --out graph.rkyv [--stats]`

fn main() {
    let args: Vec<String> = std::env::args().skip(1).collect();
    if args.is_empty() || args.iter().any(|a| a == "--help" || a == "-h") {
        eprintln!("usage: rp-build-graph --pbf <region.osm.pbf> --out <graph.rkyv> [--stats]");
        if args.is_empty() {
            std::process::exit(2);
        }
        return;
    }

    eprintln!("rp-build-graph: ещё не реализован (итерация 1); аргументы: {}", args.join(" "));
    std::process::exit(1);
}
