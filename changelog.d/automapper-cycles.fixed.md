- The README and the migration guide said AutoMapper needs `PreserveReferences()` or `MaxDepth(...)` for a
  cycle. It keeps the reference with no configuration, checked on 9.0.0, 12.0.1, 14.0.0 and 15.1.4. A test
  against the real package now holds that line.
