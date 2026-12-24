# Third party notices

## AutoMapper 14.0.0

`Mapsicle.Compat` lets code written against AutoMapper 9 to 14 run on Mapsicle. It is an independent
project, not affiliated with, endorsed by or supported by AutoMapper or its owners. It does not
contain or reference the AutoMapper package. Nothing in it comes from version 15 or later, which are
under a different licence.

**Parts of it are adapted from the source of AutoMapper 14.0.0**, the last version published under
the MIT licence. They were restructured and partly rewritten, but they started from that source and
still contain lines of it. In `src/Mapsicle.Compat` they are:

- `Api/`: the public interfaces, attributes and exceptions, whose names and signatures have to be the
  same for calling code to compile, and the text of the error messages.
- `Configuration/`: the configuration expressions, `Profile`, the naming conventions, assembly
  scanning and the validator.
- `Model/`: `TypeMap`, `MemberMap`, `ConstructorMap`, `ProfileMap` and `TypeDetails`.
- `Internal/`: the reflection helpers, `TypePair` and `MemberPath`.
- `Mappers/`: the built in mappers and the order they are asked in.
- `QueryableExtensions/`: ProjectTo.
- `Execution/`: `ExpressionTools`, `ObjectFactory`, `ProxyGenerator`, `ReferenceCycles`,
  `TypeConverters`, `ValueMapping` and `ValueResolvers`.
- `DependencyInjection/ServiceCollectionExtensions.cs`.
- `Mapper.cs`, `MapperConfiguration.cs` and `ResolutionContext.cs`.

Written for this project, reproducing the behaviour of AutoMapper 14.0.0 but not its code: in
`Execution/`, `TypeMapPlanBuilder`, `PlanSlot`, `RequestPlans`, `ContextCalls`, `Loops` and
`MappingFailures`, which build and run the mapping code and stop it before the stack runs out, and
`Api/EarlierVersions.cs`.

`tests/Mapsicle.Compat.AutoMapper14Suite/upstream` holds AutoMapper 14.0.0's own tests, unmodified.
They are not part of any package.

The licence that covers the adapted parts and the tests:

> The MIT License (MIT)
>
> Copyright (c) 2010 Jimmy Bogard
>
> Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
> associated documentation files (the "Software"), to deal in the Software without restriction,
> including without limitation the rights to use, copy, modify, merge, publish, distribute,
> sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is
> furnished to do so, subject to the following conditions:
>
> The above copyright notice and this permission notice shall be included in all copies or
> substantial portions of the Software.
>
> THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT
> NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
> NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM,
> DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT
> OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

## AutoMapper.Extensions.EnumMapping 4.1.0

`src/Mapsicle.Compat/Companions/EnumMapping` is the source of AutoMapper.Extensions.EnumMapping 4.1.0,
its last version for AutoMapper 14, unmodified apart from encoding and white space. Nothing in it comes
from version 5 or later, which are made for later versions of AutoMapper.
`tests/Mapsicle.Compat.CompanionSuite/upstream/EnumMapping` holds its own tests, unmodified. They are not
part of any package.

The licence that covers both:

> MIT License
>
> Copyright (c) 2019 AutoMapper.Extensions.EnumMapping
>
> Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
> associated documentation files (the "Software"), to deal in the Software without restriction,
> including without limitation the rights to use, copy, modify, merge, publish, distribute,
> sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is
> furnished to do so, subject to the following conditions:
>
> The above copyright notice and this permission notice shall be included in all copies or
> substantial portions of the Software.
>
> THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT
> NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
> NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM,
> DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT
> OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

## AutoMapper.Extensions.ExpressionMapping 8.0.0

`src/Mapsicle.Compat/Companions/ExpressionMapping` is the source of
AutoMapper.Extensions.ExpressionMapping 8.0.0, its last version for AutoMapper 14, with small changes:
helpers the drop-in already had were taken out, its messages are constants instead of a resource file,
and it stops before the stack runs out. Nothing in it comes from version 9 or later, which are made for
later versions of AutoMapper. `tests/Mapsicle.Compat.CompanionSuite/upstream/ExpressionMapping` holds
its own tests, unmodified. They are not part of any package.

The licence that covers both:

> The MIT License (MIT)
>
> Copyright (c) 2010 Jimmy Bogard
>
> Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
> associated documentation files (the "Software"), to deal in the Software without restriction,
> including without limitation the rights to use, copy, modify, merge, publish, distribute,
> sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is
> furnished to do so, subject to the following conditions:
>
> The above copyright notice and this permission notice shall be included in all copies or
> substantial portions of the Software.
>
> THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT
> NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
> NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM,
> DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT
> OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

## AutoMapper.Collection 11.0.0

`src/Mapsicle.Compat/Companions/Collection` is the source of AutoMapper.Collection 11.0.0, its last
version for AutoMapper 14, with small changes: helpers the drop-in already had were taken out, and a
custom mapper is looked up in the configuration that has it. Nothing in it comes from version 12 or
later, which are made for later versions of AutoMapper. `tests/Mapsicle.Compat.CompanionSuite/upstream/Collection`
holds its own tests, unmodified. They are not part of any package.

The licence that covers both:

> The MIT License (MIT)
>
> Copyright (c) 2015 Tyler Carlson
>
> Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
> associated documentation files (the "Software"), to deal in the Software without restriction,
> including without limitation the rights to use, copy, modify, merge, publish, distribute,
> sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is
> furnished to do so, subject to the following conditions:
>
> The above copyright notice and this permission notice shall be included in all copies or
> substantial portions of the Software.
>
> THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT
> NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
> NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM,
> DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT
> OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

## NeinLinq

`src/Mapsicle.Compat/QueryableExtensions/QueryRewriting.cs` has a visitor, `NullSafeQuery`, adapted
from the copy of NeinLinq's null safe query rewriter in AutoMapper 14.0.0, and
`src/Mapsicle.Compat/Companions/ExpressionMapping/NullsafeQueryRewriter.cs` is the copy of the same
rewriter in AutoMapper.Extensions.ExpressionMapping 8.0.0. Its licence is:

> The MIT License (MIT)
>
> Copyright (c) 2014-2018 Axel Heer
>
> Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
> associated documentation files (the "Software"), to deal in the Software without restriction,
> including without limitation the rights to use, copy, modify, merge, publish, distribute,
> sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is
> furnished to do so, subject to the following conditions:
>
> The above copyright notice and this permission notice shall be included in all copies or
> substantial portions of the Software.
>
> THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT
> NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
> NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM,
> DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT
> OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

## Libraries inside the Mapsicle.Migrate tool

A dotnet tool carries the libraries it runs on. The `Mapsicle.Migrate` package contains, unchanged,
Microsoft.CodeAnalysis 4.8.0, Microsoft.CodeAnalysis.CSharp 4.8.0 and System.IO.Hashing, all from the
.NET project and under the MIT licence:

> The MIT License (MIT)
>
> Copyright (c) .NET Foundation and Contributors
>
> All rights reserved.
>
> Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
> associated documentation files (the "Software"), to deal in the Software without restriction,
> including without limitation the rights to use, copy, modify, merge, publish, distribute,
> sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is
> furnished to do so, subject to the following conditions:
>
> The above copyright notice and this permission notice shall be included in all copies or
> substantial portions of the Software.
>
> THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT
> NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
> NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM,
> DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT
> OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
