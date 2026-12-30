// What a mod must not be able to do to its host. HostileModTests writes the misdeed into
// the mod's folder as mode.txt.
wit_bindgen::generate!({ world: "test:fixture/hostile", path: "wit", generate_all });

use std::cell::{Cell, RefCell};
use test::fixture::values;
use tinyecs::modding::ecs::{PacketFilter, Schedule, System, Term, Trigger};

thread_local! {
    static APP: RefCell<Option<App>> = RefCell::new(None);
    static TICKS: Cell<u32> = Cell::new(0);
}

struct Hostile;

fn mode() -> String {
    std::fs::read_to_string("/mode.txt").unwrap()
}

fn system(name: &str) -> System {
    let s = System::new(name);
    s.add_commands();
    s
}

fn late(what: impl FnOnce(&App)) {
    APP.with(|a| what(a.borrow().as_ref().unwrap()));
}

fn send(c: &Commands) {
    values::send(c, "test/ping", &1i32.to_le_bytes());
}

impl Guest for Hostile {
    fn setup(app: App) {
        let tick = system("tick");
        tick.add_query(&[Term::Ref("test/pos".into())]);
        app.add_systems(Schedule::Update, &[&tick]);
        match mode().as_str() {
            "cycle" => tick.after(&tick),
            "unknown-observer" => app.add_observer(&Trigger::OnAdd("test/nope".into()), &system("on-ping")),
            "endless-events" => app.add_observer(&Trigger::OnEvent("test/ping".into()), &system("on-ping")),
            "packets" => app.add_observer(
                &Trigger::OnPacket(PacketFilter { direction: PacketDirection::Outgoing, ids: vec![] }),
                &system("on-out"),
            ),
            _ => {}
        }
        APP.with(|a| *a.borrow_mut() = Some(app)); // kept, to use it when setup is over
    }

    fn tick(c: Commands, all: Query) {
        let first = TICKS.replace(TICKS.get() + 1) == 0;
        match mode().as_str() {
            "late-system" => late(|app| app.add_systems(Schedule::Update, &[&system("tick")])),
            "late-observer" => late(|app| app.add_observer(&Trigger::OnEvent("test/ping".into()), &system("on-ping"))),
            "endless-loop" => loop {
                std::hint::black_box(0);
            },
            "memory" => {
                std::hint::black_box(vec![1u8; 256 << 20]);
                c.spawn(); // got it
            }
            "remove" => all.entities().iter().for_each(|e| c.remove(*e, &["test/pos".to_string()])),
            "endless-events" | "packets" if first => send(&c),
            _ => {}
        }
    }

    fn on_ping(_e: u64, c: Commands) {
        send(&c);
    }

    fn on_out(_d: PacketDirection, _p: Vec<u8>, c: Commands) -> Verdict {
        send(&c);
        Verdict::Block
    }
}

export!(Hostile);
