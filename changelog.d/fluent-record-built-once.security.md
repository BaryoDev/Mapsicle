- `Mapsicle.Fluent`: a destination with no parameterless constructor, such as a positional record,
  was built twice at every level when the configuration reached one of its members. The core
  built it whole with every nested member mapped by convention, and the fluent mapper then mapped
  those members again and dropped the first copy. The cost grew with the square of the depth: a
  chain of 400 records read one source property 80,600 times and allocated 5 MB, where the same
  chain of classes read it 400 times. Since the depth of a linked request body is data, a deep
  enough one cost seconds and gigabytes. Such a destination is now built once, through its
  constructor, with each nested member the configuration reaches mapped by the fluent mapper.
