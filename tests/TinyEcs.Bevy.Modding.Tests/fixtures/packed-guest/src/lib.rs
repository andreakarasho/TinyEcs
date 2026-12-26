// Fixture of PackedColumnTests: two systems that read a column at once, change it and
// write it back at once.

wit_bindgen::generate!({ world: "test:packed/packed", path: "wit", generate_all });

use test::packed::columns;
use tinyecs::modding::ecs::{Schedule, System, Term};

struct Fixture;

impl Guest for Fixture {
    fn setup(app: App) {
        let drift = System::new("drift");
        drift.add_query(&[Term::Mut("test/pos".into()), Term::Ref("test/vel".into())]);
        let climb = System::new("climb");
        climb.add_query(&[Term::Mut("test/point".into())]);
        app.add_systems(Schedule::Update, &[&drift, &climb]);
    }

    // Two s32 in one word: x below, y above.
    fn drift(movers: Query) {
        let mut pos = columns::read(&movers, 0, "test/pos");
        let vel = columns::read(&movers, 1, "test/vel");
        for (p, v) in pos.iter_mut().zip(&vel) {
            let x = (*p as i32).wrapping_add(*v as i32);
            let y = ((*p >> 32) as i32).wrapping_add((*v >> 32) as i32);
            *p = x as u32 as u64 | (y as u32 as u64) << 32;
        }
        columns::write(&movers, 0, "test/pos", &pos);
    }

    // Three s32 in two words: x and y, then z and four bytes of nothing.
    fn climb(points: Query) {
        let mut words = columns::read(&points, 0, "test/point");
        for w in words.chunks_exact_mut(2) {
            w[1] = (w[1] as i32 + 1) as u32 as u64;
        }
        columns::write(&points, 0, "test/point", &words);
    }
}

export!(Fixture);
