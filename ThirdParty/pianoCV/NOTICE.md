## pianoCV geometry core

The Rust files under `Native/Layout/src/core` and the steep-board landmark fixture come from [pianoCV](https://github.com/matheusfillipe/pianoCV/tree/b7a75edb399e3083c75b00dccf73c03dea4f5853/core), revision `b7a75edb399e3083c75b00dccf73c03dea4f5853`, distributed under the included Apache License 2.0. The port adds 25- and 37-key layout hypotheses and relocates the test fixture. The Unity C ABI, frame-coordinate conversion, and current-exposure validation are project additions.

The Rust build uses Serde under its Apache License 2.0 option. Its source is available at [serde-rs/serde](https://github.com/serde-rs/serde).
