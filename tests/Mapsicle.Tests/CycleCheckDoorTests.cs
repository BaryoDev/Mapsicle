using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Mapsicle.Tests
{
    /// <summary>
    /// The cycle check against each way into the core and the factory. Each test is one hazard
    /// and runs through every door, because each door keeps its own path state and a fix to one
    /// has left the others behind before.
    /// </summary>
    [Collection("StaticMapperTests")]
    public class CycleCheckDoorTests
    {
        private readonly bool _usesPathCache;

        public CycleCheckDoorTests() : this(usesPathCache: true) { }

        protected CycleCheckDoorTests(bool usesPathCache) => _usesPathCache = usesPathCache;

        /// <summary>A factory whose path cache is on or off as this run of the class asks.</summary>
        private IMapperInstance NewFactory(MapperOptions? options = null)
        {
            var factory = (MapperInstance)MapperFactory.Create(options);
            factory.UsesPathCache = _usesPathCache;
            return factory;
        }

        /// <summary>
        /// Runs both on threads of their own, each started with the caller's execution context, so
        /// both run at once however busy the thread pool is. With Task.Run, a busy pool left both
        /// tasks queued and Task.WaitAll ran them inline one after the other.
        /// </summary>
        internal static (T First, T Second) OnTwoThreads<T>(Func<T> first, Func<T> second)
        {
            T a = default!, b = default!;
            Exception? failure = null;
            var one = new Thread(() => { try { a = first(); } catch (Exception ex) { failure = ex; } });
            var two = new Thread(() => { try { b = second(); } catch (Exception ex) { failure = ex; } });
            one.Start();
            two.Start();
            one.Join();
            two.Join();
            if (failure != null) throw new InvalidOperationException("A map on one of the two threads threw.", failure);
            return (a, b);
        }

        public enum Door
        {
            CoreUntyped,
            CoreTyped,
            CoreOnto,
            CoreList,
            CoreTypedList,
            FactoryUntyped,
            FactoryList,
            FactoryOnto,
        }

        public static IEnumerable<object[]> Doors() =>
            Enum.GetValues(typeof(Door)).Cast<Door>().Select(door => new object[] { door });

        private static TDest? Through<TSource, TDest>(Door door, TSource source, IMapperInstance factory)
            where TSource : class
            where TDest : class, new()
        {
            switch (door)
            {
                case Door.CoreUntyped: return Mapper.MapTo<TDest>(source);
                case Door.CoreTyped: return source.MapTo<TSource, TDest>();
                case Door.CoreOnto: return source.Map(new TDest());
                case Door.CoreList: return ((IEnumerable)new List<TSource> { source }).MapTo<TDest>()[0];
                case Door.CoreTypedList: return new List<TSource> { source }.MapTo<TSource, TDest>()[0];
                case Door.FactoryUntyped: return factory.MapTo<TDest>(source);
                case Door.FactoryList: return factory.MapTo<TDest>((IEnumerable)new List<TSource> { source })[0];
                case Door.FactoryOnto: return factory.Map(source, new TDest());
                default: throw new ArgumentOutOfRangeException(nameof(door));
            }
        }

        private static bool Finishes(Action action)
        {
            var worker = new Thread(() => action()) { IsBackground = true };
            worker.Start();
            return worker.Join(TimeSpan.FromSeconds(10));
        }

        // ---- The same source into a second destination type --------------------------------------

        public class MxNode { public string Name { get; set; } = ""; public MxNode? Next { get; set; } }
        public class MxOuterDto { public string Name { get; set; } = ""; public MxLeafDto? Next { get; set; } }
        public class MxLeafDto { public string Name { get; set; } = ""; }

        [Theory]
        [MemberData(nameof(Doors))]
        public void ASourceMapsIntoASecondDestinationTypeOnItsOwnPath(Door door)
        {
            // The node is its own Next, but the member it lands in is a different type, so this is
            // a second map of the node, not a repeat of the first.
            var node = new MxNode { Name = "n" };
            node.Next = node;

            var dto = Through<MxNode, MxOuterDto>(door, node, NewFactory());

            Assert.Equal("n", dto!.Next?.Name);
        }

        // ---- Sibling tasks -----------------------------------------------------------------------

        public class MxGate
        {
            [IgnoreMap] public Barrier? Barrier { get; set; }
            private string _name = "";
            public string Name
            {
                get
                {
                    // Each map runs on a thread of its own, so the other always arrives. The
                    // timeout only ends the test if a map never gets here.
                    if (Barrier != null && !Barrier.SignalAndWait(TimeSpan.FromSeconds(60)))
                    {
                        throw new TimeoutException("The two child maps were not inside the child at the same time.");
                    }

                    return _name;
                }
                set => _name = value;
            }
            public MxGate? Next { get; set; }
        }

        public class MxGateDto { public string Name { get; set; } = ""; public MxGateDto? Next { get; set; } }

        public class MxSpawner
        {
            [IgnoreMap] public Func<MxGate, MxGateDto?>? MapChild { get; set; }
            [IgnoreMap] public MxGate? Child { get; set; }
            public string Name { get; set; } = "";
            public MxSpawner? Next { get; set; }

            public string? Pair
            {
                get
                {
                    if (MapChild is null || Child is null) return null;

                    // Both tasks are inside the child at once: each waits at the barrier for the other.
                    Child.Barrier = new Barrier(2);
                    var (first, second) = OnTwoThreads(() => MapChild(Child), () => MapChild(Child));
                    return $"{first?.Name}/{second?.Name}";
                }
            }
        }

        public class MxSpawnerDto { public string Name { get; set; } = ""; public string? Pair { get; set; } }

        [Theory]
        [MemberData(nameof(Doors))]
        public void SiblingTasksBothMapTheSameChild(Door door)
        {
            // A child that one task is mapping is not on the path of its sibling.
            var factory = NewFactory();
            var spawner = new MxSpawner { Name = "p", Child = new MxGate { Name = "c" } };
            spawner.MapChild = child => Through<MxGate, MxGateDto>(door, child, factory);

            var dto = Through<MxSpawner, MxSpawnerDto>(door, spawner, factory);

            Assert.Equal("c/c", dto!.Pair);
        }

        // ---- Parallel bodies -----------------------------------------------------------------------

        public class MxShared
        {
            [IgnoreMap] public int OwnerThread { get; set; }
            [IgnoreMap] public ManualResetEventSlim OwnerInside { get; } = new();
            [IgnoreMap] public ManualResetEventSlim OtherDone { get; } = new();
            public string Name { get; set; } = "s";
            public MxShared? Next { get; set; }

            // On the calling thread, holds this map open until the other thread has mapped the
            // same instance. The timeout only ends the test if the other map never gets here.
            public string Gate
            {
                get
                {
                    if (Environment.CurrentManagedThreadId == OwnerThread)
                    {
                        OwnerInside.Set();
                        if (!OtherDone.Wait(TimeSpan.FromSeconds(60))) throw new TimeoutException("The other body never mapped the node.");
                    }

                    return "g";
                }
            }
        }

        public class MxSharedDto { public string Name { get; set; } = ""; public MxSharedDto? Next { get; set; } public string Gate { get; set; } = ""; }

        public class MxLooper
        {
            [IgnoreMap] public Action? Loop { get; set; }
            public string Name { get; set; } = "l";
            public MxLooper? Next { get; set; }
            public string? Fire { get { Loop?.Invoke(); return "f"; } }
        }

        public class MxLooperDto { public string Name { get; set; } = ""; public string? Fire { get; set; } }

        [Theory]
        [MemberData(nameof(Doors))]
        public void TwoBodiesWithOneContextEachMapTheSameNode(Door door)
        {
            // What Parallel.ForEach does when it runs one body inline: one body on the calling
            // thread and one on another thread, both under the calling map's context. The first is
            // inside the shared node when the second maps it. The node is not an ancestor of the
            // second, but the factory's path was shared with the calling thread, so the second read
            // it as a repeat and got null. Both bodies are started by hand, so they always overlap.
            var factory = NewFactory();
            var shared = new MxShared();
            var nulls = 0;
            var looper = new MxLooper();
            looper.Loop = () =>
            {
                shared.OwnerThread = Environment.CurrentManagedThreadId;
                Exception? failure = null;
                var other = new Thread(() =>
                {
                    try
                    {
                        if (!shared.OwnerInside.Wait(TimeSpan.FromSeconds(60))) throw new TimeoutException("The calling thread's body never entered the node.");
                        if (Through<MxShared, MxSharedDto>(door, shared, factory) is null) Interlocked.Increment(ref nulls);
                    }
                    catch (Exception ex)
                    {
                        failure = ex;
                    }
                    finally
                    {
                        shared.OtherDone.Set();
                    }
                });
                other.Start();
                if (Through<MxShared, MxSharedDto>(door, shared, factory) is null) Interlocked.Increment(ref nulls);
                other.Join();
                if (failure != null) throw new InvalidOperationException("The body on the other thread threw.", failure);
            };

            Through<MxLooper, MxLooperDto>(door, looper, factory);

            Assert.True(shared.OwnerInside.IsSet, "The calling thread's body never entered the node.");
            Assert.Equal(0, nulls);
        }

        [Fact]
        public void ManyParallelBodiesMapTheSameNode()
        {
            // The same without the orchestration, as a caller would write it.
            var factory = NewFactory();
            var shared = new MxNode { Name = "s" };
            var nulls = 0;
            var looper = new MxLooper();
            looper.Loop = () =>
            {
                var results = new ConcurrentBag<MxNodeDto?>();
                Parallel.For(0, 400, _ =>
                {
                    Thread.SpinWait(5000);
                    results.Add(factory.MapTo<MxNodeDto>(shared));
                });
                Interlocked.Add(ref nulls, results.Count(dto => dto is null));
            };

            for (var round = 0; round < 10; round++) factory.MapTo<MxLooperDto>(looper);

            Assert.Equal(0, nulls);
        }

        [Fact]
        public void AnAssemblyNamedLikeTheFrameworkIsNotTheFramework()
        {
            static System.Reflection.Assembly Named(string name) =>
                System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(
                    new System.Reflection.AssemblyName(name), System.Reflection.Emit.AssemblyBuilderAccess.Run);

            // Any assembly can be called System or Microsoft.Contoso.Models. The framework is told
            // apart by the key its assemblies are signed with.
            Assert.False(Mapper.IsFrameworkAssembly(Named("SystemsCo.Model")));
            Assert.False(Mapper.IsFrameworkAssembly(Named("Microsofty.Tools")));
            Assert.False(Mapper.IsFrameworkAssembly(Named("System")));
            Assert.False(Mapper.IsFrameworkAssembly(Named("System.Collections")));
            Assert.False(Mapper.IsFrameworkAssembly(Named("Microsoft.Contoso.Models")));
            Assert.False(Mapper.IsFrameworkAssembly(typeof(CycleCheckDoorTests).Assembly));
            Assert.False(Mapper.IsFrameworkAssembly(typeof(Assert).Assembly));

            Assert.True(Mapper.IsFrameworkAssembly(typeof(object).Assembly));
            Assert.True(Mapper.IsFrameworkAssembly(typeof(Uri).Assembly));
            Assert.True(Mapper.IsFrameworkAssembly(typeof(List<int>).Assembly));
            Assert.True(Mapper.IsFrameworkAssembly(typeof(LinkedList<int>).Assembly));
            Assert.True(Mapper.IsFrameworkAssembly(typeof(System.Collections.ObjectModel.ObservableCollection<int>).Assembly));
            Assert.True(Mapper.IsFrameworkAssembly(typeof(Enumerable).Assembly));
            Assert.True(Mapper.IsFrameworkAssembly(typeof(ConcurrentBag<int>).Assembly));
        }

        public class MxContosoOwner<TPet> { public string Name { get; set; } = ""; public TPet? Pet { get; set; } }

        public class MxContosoOwnerDto
        {
            public static int Built;
            public MxContosoOwnerDto() { Built++; }
            public string Name { get; set; } = "";
            public MxContosoPetDto? Pet { get; set; }
        }

        public class MxContosoPetDto { public string Name { get; set; } = ""; public MxContosoOwnerDto? Owner { get; set; } }

        /// <summary>
        /// A List&lt;int&gt; with a Name and an MxContosoOwner of itself, in an assembly of the given name.
        /// </summary>
        private static Type PetIn(string assemblyName)
        {
            var assembly = System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(
                new System.Reflection.AssemblyName(assemblyName), System.Reflection.Emit.AssemblyBuilderAccess.Run);
            var type = assembly.DefineDynamicModule(assemblyName).DefineType(
                assemblyName + ".Pet", System.Reflection.TypeAttributes.Public | System.Reflection.TypeAttributes.Class, typeof(List<int>));
            Property(type, "Name", typeof(string));
            Property(type, "Owner", typeof(MxContosoOwner<>).MakeGenericType(type));
            return type.CreateTypeInfo()!.AsType();

            static void Property(System.Reflection.Emit.TypeBuilder type, string name, Type propertyType)
            {
                const System.Reflection.MethodAttributes accessor =
                    System.Reflection.MethodAttributes.Public | System.Reflection.MethodAttributes.SpecialName | System.Reflection.MethodAttributes.HideBySig;
                var field = type.DefineField("_" + name, propertyType, System.Reflection.FieldAttributes.Private);
                var get = type.DefineMethod("get_" + name, accessor, propertyType, Type.EmptyTypes);
                var il = get.GetILGenerator();
                il.Emit(System.Reflection.Emit.OpCodes.Ldarg_0);
                il.Emit(System.Reflection.Emit.OpCodes.Ldfld, field);
                il.Emit(System.Reflection.Emit.OpCodes.Ret);
                var set = type.DefineMethod("set_" + name, accessor, null, new[] { propertyType });
                il = set.GetILGenerator();
                il.Emit(System.Reflection.Emit.OpCodes.Ldarg_0);
                il.Emit(System.Reflection.Emit.OpCodes.Ldarg_1);
                il.Emit(System.Reflection.Emit.OpCodes.Stfld, field);
                il.Emit(System.Reflection.Emit.OpCodes.Ret);
                var property = type.DefineProperty(name, System.Reflection.PropertyAttributes.None, propertyType, null);
                property.SetGetMethod(get);
                property.SetSetMethod(set);
            }
        }

        [Theory]
        [MemberData(nameof(Doors))]
        public void ACollectionClassInAnAssemblyNamedLikeTheFrameworkIsWalkedAsTheCallersOwn(Door door)
        {
            // Taken for the framework by its name, the pet was judged by its int elements alone,
            // its Owner went unread, and the owner repeated down to MaxDepth: 17 owners on the
            // factory. Walked as a class of the caller's own, the owner is caught at its first repeat.
            var petType = PetIn("Microsoft.Contoso.Models");
            var pet = (List<int>)Activator.CreateInstance(petType)!;
            var ownerType = typeof(MxContosoOwner<>).MakeGenericType(petType);
            var root = Activator.CreateInstance(ownerType)!;
            ownerType.GetProperty("Name")!.SetValue(root, "o");
            ownerType.GetProperty("Pet")!.SetValue(root, pet);
            petType.GetProperty("Name")!.SetValue(pet, "d");
            petType.GetProperty("Owner")!.SetValue(pet, root);

            MxContosoOwnerDto.Built = 0;
            // Through the door as the owner's own type: a typed door given object maps object.
            var through = typeof(CycleCheckDoorTests)
                .GetMethod(nameof(Through), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                .MakeGenericMethod(ownerType, typeof(MxContosoOwnerDto));
            var dto = (MxContosoOwnerDto?)through.Invoke(null, new object[] { door, root, NewFactory() });

            Assert.Equal("d", dto!.Pet?.Name);
            if (door is Door.CoreOnto or Door.FactoryOnto)
            {
                Assert.Equal(2, MxContosoOwnerDto.Built);
                Assert.Null(dto.Pet!.Owner!.Pet);
            }
            else
            {
                Assert.Equal(1, MxContosoOwnerDto.Built);
                Assert.Null(dto.Pet!.Owner);
            }
        }

        // ---- A throwing hook or logger -------------------------------------------------------------

        public class MxFragile
        {
            [IgnoreMap] public bool Fail { get; set; }
            public string Name { get; set; } = "";
            public MxFragile? Next { get; set; }

            public string? Probe
            {
                get
                {
                    if (!Fail) return null;
                    Fail = false;
                    throw new InvalidOperationException("stop");
                }
            }
        }

        public class MxFragileDto { public string Name { get; set; } = ""; public MxFragileDto? Next { get; set; } public string? Probe { get; set; } }

        [Theory]
        [MemberData(nameof(Doors))]
        public void AMapThatThrowsLeavesNothingOnThePath(Door door)
        {
            var factory = NewFactory();
            var child = new MxFragile { Name = "b", Fail = true };
            var root = new MxFragile { Name = "a", Next = child };

            Assert.ThrowsAny<Exception>(() => Through<MxFragile, MxFragileDto>(door, root, factory));
            var dto = Through<MxFragile, MxFragileDto>(door, root, factory);

            Assert.Equal("a", dto!.Name);
            Assert.Equal("b", dto.Next?.Name);
        }

        [Theory]
        [MemberData(nameof(Doors))]
        public void ALoggerThatThrowsOnARepeatLeavesNothingOnThePath(Door door)
        {
            var throwOnce = true;
            void Log(string message)
            {
                if (!throwOnce) return;
                throwOnce = false;
                throw new InvalidOperationException(message);
            }

            var factory = NewFactory(new MapperOptions { Logger = Log });
            var node = new MxNode { Name = "n" };
            node.Next = node;

            var saved = Mapper.Logger;
            Mapper.Logger = Log;
            try
            {
                Assert.ThrowsAny<Exception>(() => Through<MxNode, MxNodeDto>(door, node, factory));
                var dto = Through<MxNode, MxNodeDto>(door, node, factory);

                Assert.Equal("n", dto!.Name);
            }
            finally
            {
                Mapper.Logger = saved;
            }
        }

        public class MxNodeDto { public string Name { get; set; } = ""; public MxNodeDto? Next { get; set; } }

        public class MxSecondDto { public string Name { get; set; } = ""; public MxSecondDto? Next { get; set; } }

        public class MxTwoWay
        {
            // A field: a delegate property can hold anything, so the type would be checked from the first level.
            public Func<MxTwoWay, MxSecondDto?>? MapSecond;
            public string Name { get; set; } = "";
            public MxTwoWay? Next { get; set; }

            // Past MaxDepth, maps itself into a second type, which is not a repeat.
            public string? Second => MapSecond?.Invoke(this)?.Name;
        }

        public class MxTwoWayDto { public string Name { get; set; } = ""; public string? Second { get; set; } }
        public class MxTwoWayHolder { public MxTwoWay? Inner { get; set; } }
        public class MxTwoWayHolderDto { public MxTwoWayDto? Inner { get; set; } }

        [Theory]
        [MemberData(nameof(Doors))]
        public void PastMaxDepthASourceMapsIntoASecondType(Door door)
        {
            var factory = NewFactory(new MapperOptions { MaxDepth = 1 });
            var inner = new MxTwoWay { Name = "s" };
            inner.MapSecond = self => Through<MxTwoWay, MxSecondDto>(door, self, factory);

            var savedDepth = Mapper.MaxDepth;
            Mapper.MaxDepth = 1;
            try
            {
                var dto = Through<MxTwoWayHolder, MxTwoWayHolderDto>(door, new MxTwoWayHolder { Inner = inner }, factory);

                Assert.Equal("s", dto!.Inner?.Second);
            }
            finally
            {
                Mapper.MaxDepth = savedDepth;
            }
        }

        public class MxDeep
        {
            // A field, like the others: see MxTwoWay.
            public Func<MxDeep, string?>? Retry;
            public string Name { get; set; } = "";
            public MxDeep? Next { get; set; }
            public string? Outcome => Retry?.Invoke(this);
        }

        public class MxDeepDto { public string Name { get; set; } = ""; public MxDeepDto? Next { get; set; } public string? Outcome { get; set; } }

        [Fact]
        public void AStepRefusedForStackAfterItWasRecordedIsTakenOutWhenTheLoggerThrows()
        {
            // The step for a node is recorded before the stack is asked. Here the stack runs out,
            // the refusal is logged and the logger throws. A getter one level down catches that
            // and maps the refused node again, from a shallow stack. Left behind, the step would
            // refuse it as a repeat of itself.
            var nodes = Enumerable.Range(0, 50_000).Select(i => new MxDeep { Name = "n" + i }).ToArray();
            for (var i = 0; i + 1 < nodes.Length; i++) nodes[i].Next = nodes[i + 1];

            int? refusedAt = null;
            var armed = false;
            void Log(string message)
            {
                if (!armed || refusedAt != null || !message.Contains("Stack nearly exhausted")) return;
                refusedAt = int.Parse(new string(message.Where(char.IsDigit).ToArray()));
                throw new InvalidOperationException(message);
            }

            string? outcome = null;
            nodes[0].Retry = self =>
            {
                self.Retry = null;
                armed = true;
                try
                {
                    Mapper.MapTo<MxDeepDto>(self.Next);
                    return "not refused";
                }
                catch (Exception)
                {
                    armed = false;
                    return Mapper.MapTo<MxDeepDto>(nodes[refusedAt!.Value]) is null ? "refused as a repeat" : "mapped";
                }
            };

            var saved = Mapper.Logger;
            Mapper.Logger = Log;
            try
            {
                var worker = new Thread(() => outcome = Mapper.MapTo<MxDeepDto>(nodes[0])?.Outcome, 256 * 1024);
                worker.Start();
                worker.Join();
            }
            finally
            {
                Mapper.Logger = saved;
            }

            Assert.NotNull(refusedAt);
            Assert.Equal("mapped", outcome);
        }

        [Fact]
        public void TheFactoryLooksUpEachLevelOfADeepChainOnce()
        {
            // A node can hold a node, so every level is checked. The check walked every map above
            // it, 719,400 frames for this chain; a lookup per level is what it should cost.
            var nodes = Enumerable.Range(0, 1200).Select(i => new MxNode { Name = "n" + i }).ToArray();
            for (var i = 0; i + 1 < nodes.Length; i++) nodes[i].Next = nodes[i + 1];
            var factory = NewFactory();

            var length = 0;
            long lookups = 0, walked = 0;
            var worker = new Thread(() =>
            {
                var lookupsBefore = MapperInstance.PathLookupsOnThisThread;
                var walkedBefore = MapperInstance.PathFramesWalkedOnThisThread;
                for (var at = factory.MapTo<MxNodeDto>(nodes[0]); at != null; at = at.Next) length++;
                lookups = MapperInstance.PathLookupsOnThisThread - lookupsBefore;
                walked = MapperInstance.PathFramesWalkedOnThisThread - walkedBefore;
            }, 64 * 1024 * 1024);
            worker.Start();
            worker.Join();

            Assert.Equal(1200, length);
            Assert.Equal(1200, lookups);
            if (_usesPathCache)
            {
                // A hash lookup per level. One rebuild of the cache from the path would walk at
                // most 1,200 frames; a return to the walk above every level walks 719,400.
                Assert.InRange(walked, 0, 1200);
            }
            else
            {
                // Without the cache each level walks every frame above it: 0 + 1 + ... + 1,199.
                Assert.Equal(719_400, walked);
            }
        }

        // ---- Generic and derived classes -----------------------------------------------------------

        public class MxPet<T> { public string Name { get; set; } = ""; }
        public class MxDog<T> : MxPet<T> { public MxOwner<T>? Owner { get; set; } }
        public class MxOwner<T> { public string Name { get; set; } = ""; public List<MxPet<T>> Pets { get; set; } = new(); }

        public class MxPlainPet { public string Name { get; set; } = ""; }
        public class MxPlainDog : MxPlainPet { public MxPlainOwner? Owner { get; set; } }
        public class MxPlainOwner { public string Name { get; set; } = ""; public List<MxPlainPet> Pets { get; set; } = new(); }

        public class MxOwnerDto
        {
            public static int Built;
            public MxOwnerDto() { Built++; }
            public string Name { get; set; } = "";
            public List<MxPetDto> Pets { get; set; } = new();
        }

        public class MxPetDto { public string Name { get; set; } = ""; public MxOwnerDto? Owner { get; set; } }

        [Theory]
        [MemberData(nameof(Doors))]
        public void AGenericDerivedClassThatPointsBackCostsWhatAPlainOneDoes(Door door)
        {
            // The plain owner is the control: its cycle closes through a derived class the check
            // already sees. The generic one closes the same way, through Dog<int> : Pet<int>, and
            // built about n factorial owners for n dogs when the check missed it.
            var plain = new MxPlainOwner { Name = "o" };
            var generic = new MxOwner<int> { Name = "o" };
            for (var i = 0; i < 6; i++)
            {
                plain.Pets.Add(new MxPlainDog { Name = "d" + i, Owner = plain });
                generic.Pets.Add(new MxDog<int> { Name = "d" + i, Owner = generic });
            }

            MxOwnerDto.Built = 0;
            Through<MxPlainOwner, MxOwnerDto>(door, plain, NewFactory());
            var plainBuilt = MxOwnerDto.Built;

            MxOwnerDto.Built = 0;
            var dto = Through<MxOwner<int>, MxOwnerDto>(door, generic, NewFactory());

            Assert.Equal(6, dto!.Pets.Count);
            Assert.Equal(plainBuilt, MxOwnerDto.Built);
        }

        public class MxCountedPet : IEnumerable<int>
        {
            public string Name { get; set; } = "";
            public IEnumerator<int> GetEnumerator() { yield break; }
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }

        public class MxCountedDog : MxCountedPet { public MxCountedOwner? Owner { get; set; } }
        public class MxCountedOwner { public string Name { get; set; } = ""; public MxCountedPet? Pet { get; set; } }

        public class MxCountedOwnerDto
        {
            public static int Built;
            public MxCountedOwnerDto() { Built++; }
            public string Name { get; set; } = "";
            public MxCountedPetDto? Pet { get; set; }
        }

        public class MxCountedPetDto { public string Name { get; set; } = ""; public MxCountedOwnerDto? Owner { get; set; } }

        [Theory]
        [MemberData(nameof(Doors))]
        public void ACollectionClassMappedAsAnObjectEndsTheCycleAtTheFirstRepeat(Door door)
        {
            // The pet is an IEnumerable<int>, but its destination is not a collection, so it is
            // mapped as an object and its dog's Owner is read. Judged by its elements alone, the
            // owner repeated down to MaxDepth: 33 owners on the core, 17 on the factory.
            var owner = new MxCountedOwner { Name = "o" };
            owner.Pet = new MxCountedDog { Name = "d", Owner = owner };

            MxCountedOwnerDto.Built = 0;
            var dto = Through<MxCountedOwner, MxCountedOwnerDto>(door, owner, NewFactory());

            Assert.Equal("d", dto!.Pet?.Name);
            if (door is Door.CoreOnto or Door.FactoryOnto)
            {
                // Mapping onto an existing destination does not put the root on the path, so the
                // owner is copied once, and that copy's pet is the repeat.
                Assert.Equal(2, MxCountedOwnerDto.Built);
                Assert.Equal("o", dto.Pet!.Owner?.Name);
                Assert.Null(dto.Pet.Owner!.Pet);
            }
            else
            {
                Assert.Equal(1, MxCountedOwnerDto.Built);
                Assert.Null(dto.Pet!.Owner);
            }
        }

        // ---- Collection types that hold themselves -------------------------------------------------

        public class MxA : IEnumerable<MxB>
        {
            public IEnumerator<MxB> GetEnumerator() { yield break; }
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }

        public class MxB : IEnumerable<MxA>
        {
            public IEnumerator<MxA> GetEnumerator() { yield break; }
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }

        public class MxPairHolder { public string Name { get; set; } = ""; public MxA? Item { get; set; } }
        public class MxPairHolderDto { public string Name { get; set; } = ""; public MxA? Item { get; set; } }

        [Theory]
        [MemberData(nameof(Doors))]
        public void TwoCollectionTypesThatHoldEachOtherDoNotHang(Door door)
        {
            // The member is null. Planning the map is what hung, walking A, B, A, B for good.
            MxPairHolderDto? dto = null;

            Assert.True(Finishes(() => dto = Through<MxPairHolder, MxPairHolderDto>(door, new MxPairHolder { Name = "h" }, NewFactory())));
            Assert.Equal("h", dto!.Name);
        }

        public class MxBag : List<MxBag> { }
        public class MxBagHolder { public string Name { get; set; } = ""; public MxBag? Bag { get; set; } }
        public class MxBagHolderDto { public string Name { get; set; } = ""; public List<MxBagHolderDto>? Bag { get; set; } }

        [Theory]
        [MemberData(nameof(Doors))]
        public void ACollectionThatHoldsItselfEnds(Door door)
        {
            var bag = new MxBag();
            bag.Add(bag);
            MxBagHolderDto? dto = null;

            Assert.True(Finishes(() => dto = Through<MxBagHolder, MxBagHolderDto>(door, new MxBagHolder { Name = "h", Bag = bag }, NewFactory())));
            Assert.Equal("h", dto!.Name);
        }

        // ---- MaxDepth past the first-repeat rule ---------------------------------------------------

        public class MxEcho
        {
            // A field: a delegate property can hold anything, so the type would be checked from the first level.
            public Func<MxEcho, MxEchoDto?>? Again;
            [IgnoreMap] public int Reads { get; set; }
            public string Name { get; set; } = "";

            // Maps itself again into the same type. The type holds no member of its own type, so
            // its instances are checked only past MaxDepth, and that is where this ends.
            public string? Echo
            {
                get
                {
                    Reads++;
                    return Again?.Invoke(this)?.Name;
                }
            }
        }

        public class MxEchoDto { public string Name { get; set; } = ""; public string? Echo { get; set; } }

        [Fact]
        public void TheFactoryStopsARepeatAtTheMaxDepthItWasGiven()
        {
            int ReadsWith(MapperOptions options)
            {
                var factory = NewFactory(options);
                var echo = new MxEcho { Name = "e" };
                echo.Again = self => factory.MapTo<MxEchoDto>(self);
                factory.MapTo<MxEchoDto>(echo);
                return echo.Reads;
            }

            var low = ReadsWith(new MapperOptions { MaxDepth = 2 });
            var standard = ReadsWith(new MapperOptions());

            Assert.Equal(3, low);
            Assert.Equal(33, standard);
        }

        // ---- The factory's path, against a second factory and a captured context ------------------

        [Fact]
        public void AMapThroughAnotherFactoryKeepsTheDepth()
        {
            // The second factory's map took over the thread's path state, and the first factory's
            // depth went back to zero at every level: the echo never reached MaxDepth and ran
            // until the stack overflowed. Stopped at 50 reads here, to fail instead.
            var factory = NewFactory(new MapperOptions { MaxDepth = 2 });
            var other = NewFactory();
            var echo = new MxEcho { Name = "e" };
            echo.Again = self =>
            {
                if (self.Reads > 50) return null;
                other.MapTo<MxLeafDto>(new MxLeafDto { Name = "x" });
                return factory.MapTo<MxEchoDto>(self);
            };

            factory.MapTo<MxEchoDto>(echo);

            Assert.Equal(3, echo.Reads);
        }

        public class MxHook
        {
            // A field, like the others: see MxTwoWay.
            public Func<MxHook, string?>? Hook;
            public string Name { get; set; } = "";
            public MxHook? Next { get; set; }
            public string? Probe => Hook?.Invoke(this);
        }

        public class MxHookDto { public string Name { get; set; } = ""; public MxHookDto? Next { get; set; } public string? Probe { get; set; } }

        [Fact]
        public void AListItemIsNotOnThePathOfAContextCapturedBeforeTheList()
        {
            var factory = NewFactory();
            var item = new MxHook { Name = "n" };
            var saved = ExecutionContext.Capture()!;
            MxHookDto? direct = null, underSaved = null;
            item.Hook = self =>
            {
                self.Hook = null;
                direct = factory.MapTo<MxHookDto>(self);
                ExecutionContext.Run(saved, _ => underSaved = factory.MapTo<MxHookDto>(self), null);
                return "read";
            };

            factory.MapTo<MxHookDto>((IEnumerable)new List<MxHook> { item });

            Assert.Null(direct);
            Assert.Equal("n", underSaved?.Name);
        }

        [Fact]
        public void AListItemStaysOnThePathAcrossAMapThroughAnotherFactory()
        {
            // The second factory's map cleared the item, which lived only in the thread's state,
            // and the item was copied again instead of refused.
            var factory = NewFactory();
            var other = NewFactory();
            var item = new MxHook { Name = "n" };
            var next = new MxHook { Name = "m" };
            MxHookDto? again = new();
            item.Hook = self =>
            {
                self.Hook = null;
                other.MapTo<MxLeafDto>(new MxLeafDto { Name = "x" });
                again = factory.MapTo<MxHookDto>(self);
                return "read";
            };

            var list = factory.MapTo<MxHookDto>((IEnumerable)new List<MxHook> { item, next });

            Assert.Null(again);
            Assert.Equal(new[] { "n", "m" }, list.Select(dto => dto.Name));
        }

        [Fact]
        public void AThreadStartedInsideAListItemSeesTheItem()
        {
            var factory = NewFactory();
            var item = new MxHook { Name = "n" };
            MxHookDto? onTheThread = new();
            item.Hook = self =>
            {
                self.Hook = null;
                var thread = new Thread(() => onTheThread = factory.MapTo<MxHookDto>(self));
                thread.Start();
                thread.Join();
                return "read";
            };

            factory.MapTo<MxHookDto>((IEnumerable)new List<MxHook> { item });

            Assert.Null(onTheThread);
        }

        [Fact]
        public void AThreadThatMappedDoesNotKeepTheFactoryAlive()
        {
            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
            WeakReference MapOnceAndDispose()
            {
                var factory = NewFactory();
                factory.MapTo<MxNodeDto>(new MxNode { Name = "n" });
                factory.Dispose();
                return new WeakReference(factory);
            }

            var weak = MapOnceAndDispose();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            Assert.False(weak.IsAlive);
        }

        [Fact]
        public void AWorkerThreadThatRefusedARepeatDoesNotKeepThePathAlive()
        {
            // A callback run on another thread under the map's context tries the node that is
            // being mapped, and is refused. Nothing opened there, so nothing closed, and the
            // worker's cache kept the inherited path, and the node, alive.
            var factory = NewFactory();
            (ExecutionContext Context, Action Run)? job = null;
            using var jobReady = new ManualResetEventSlim();
            using var jobDone = new ManualResetEventSlim();
            using var idle = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            MxHookDto? onTheWorker = new();

            // Runs the job in a frame of its own, so once it returns nothing on the worker's stack
            // holds the job's context.
            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
            void RunTheJob()
            {
                var (context, run) = job!.Value;
                job = null;
                ExecutionContext.Run(context, _ => run(), null);
                jobDone.Set();
            }

            var worker = new Thread(() =>
            {
                jobReady.Wait();
                RunTheJob();
                idle.Set();
                release.Wait();
            })
            { IsBackground = true };
            worker.Start();

            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
            WeakReference MapWithACallbackOnTheWorker()
            {
                var node = new MxHook { Name = "n" };
                node.Hook = self =>
                {
                    self.Hook = null;
                    job = (ExecutionContext.Capture()!, () => onTheWorker = factory.MapTo<MxHookDto>(self));
                    jobReady.Set();
                    jobDone.Wait();
                    return "read";
                };
                factory.MapTo<MxHookDto>(node);
                return new WeakReference(node);
            }

            var weak = MapWithACallbackOnTheWorker();
            idle.Wait();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            var alive = weak.IsAlive;
            release.Set();
            worker.Join();

            Assert.Null(onTheWorker);
            Assert.False(alive);
        }

        private sealed class MapsWhatItYielded : IEnumerable
        {
            private readonly IMapperInstance _factory;
            private readonly bool _throwFromTheItem;

            public MapsWhatItYielded(IMapperInstance factory, bool throwFromTheItem)
            {
                _factory = factory;
                _throwFromTheItem = throwFromTheItem;
            }

            public MxHookDto? AfterTheItem { get; private set; } = new();
            public MxHookDto? OnDispose { get; private set; } = new();

            public IEnumerator GetEnumerator()
            {
                var item = new MxHook { Name = "n" };
                if (_throwFromTheItem)
                {
                    item.Hook = self =>
                    {
                        self.Hook = null;
                        throw new InvalidOperationException("stop");
                    };
                }
                try
                {
                    yield return item;
                    AfterTheItem = _factory.MapTo<MxHookDto>(item);
                }
                finally
                {
                    OnDispose = _factory.MapTo<MxHookDto>(item);
                }
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AnEnumeratorMapsTheItemItYieldedOnceTheItemEnds(bool throwFromTheItem)
        {
            // The item's frame stayed on the path until the next item replaced it, so a map in the
            // enumerator's MoveNext or Dispose was refused as a repeat of the item.
            var factory = NewFactory();
            var items = new MapsWhatItYielded(factory, throwFromTheItem);

            if (throwFromTheItem)
            {
                Assert.ThrowsAny<Exception>(() => factory.MapTo<MxHookDto>(items));
            }
            else
            {
                factory.MapTo<MxHookDto>(items);
                Assert.Equal("n", items.AfterTheItem?.Name);
            }

            Assert.Equal("n", items.OnDispose?.Name);
        }
    }

    /// <summary>
    /// The same tests with the factory's path cache off, so every lookup walks the path. The
    /// cache only makes lookups faster: every result has to be the same without it.
    /// </summary>
    [Collection("StaticMapperTests")]
    public class CycleCheckDoorTestsWithoutThePathCache : CycleCheckDoorTests
    {
        public CycleCheckDoorTestsWithoutThePathCache() : base(usesPathCache: false) { }
    }
}
