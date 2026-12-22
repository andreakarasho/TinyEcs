using System;
using System.Numerics;
using TinyEcs;
using TinyEcs.Bevy;
using Xunit;

namespace TinyEcs.Tests
{
	using Stage = TinyEcs.Bevy.Stage;

	public class TransformsTests
	{
		private static App NewApp() => new App(new World(), ThreadingMode.Single).AddPlugin(new TransformPlugin());

		private static ulong Spawn(App app, Transform transform, ulong parent = 0)
		{
			var world = app.GetWorld();
			var id = world.Entity().Set(transform).ID;
			if (parent != 0)
				world.AddChild(parent, id);
			return id;
		}

		private static Vector3 G(App app, ulong entity) => app.GetWorld().Get<GlobalTransform>(entity).Translation;

		private static void AssertNear(Vector3 expected, Vector3 actual)
			=> Assert.True(Vector3.Distance(expected, actual) < 1e-4f, $"expected {expected}, got {actual}");

		[Fact]
		public void ThreeLevels()
		{
			var app = NewApp();
			var parent = Spawn(app, Transform.FromXY(10, 0));
			var child = Spawn(app, Transform.FromXY(0, 5), parent);
			var grandchild = Spawn(app, Transform.FromXYZ(1, 0, 3), child);

			app.Update();
			Assert.Equal(new Vector3(10, 0, 0), G(app, parent));
			Assert.Equal(new Vector3(10, 5, 0), G(app, child));
			Assert.Equal(new Vector3(11, 5, 3), G(app, grandchild));
		}

		[Fact]
		public void ParentRotationAndScaleApply()
		{
			var app = NewApp();
			var parent = Spawn(app, new Transform
			{
				Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2),
				Scale = new Vector3(2),
			});
			var child = Spawn(app, Transform.FromXY(1, 0), parent);

			app.Update();
			AssertNear(new Vector3(0, 2, 0), G(app, child));
		}

		// A scale that differs per axis tells scale-then-rotate from rotate-then-scale.
		[Fact]
		public void MatrixScalesThenRotatesThenTranslates()
		{
			var matrix = new Transform
			{
				Translation = new Vector3(100, 0, 0),
				Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2),
				Scale = new Vector3(2, 3, 1),
			}.ToMatrix();

			AssertNear(new Vector3(100, 2, 0), Vector3.Transform(Vector3.UnitX, matrix));
			AssertNear(new Vector3(97, 0, 0), Vector3.Transform(Vector3.UnitY, matrix));
			Assert.Equal(Matrix4x4.Identity, new Transform().ToMatrix());
			Assert.Equal(Matrix4x4.Identity, new GlobalTransform().Value);
		}

		[Theory]
		[InlineData(0, 0, 5, 0, 0, -1)]
		[InlineData(5, 0, 0, -1, 0, 0)]
		[InlineData(0, 0, -5, 0, 0, 1)]
		public void LookingAtTurnsForward(float x, float y, float z, float forwardX, float forwardY, float forwardZ)
		{
			var transform = Transform.FromXYZ(x, y, z).LookingAt(Vector3.Zero, Vector3.UnitY);
			AssertNear(new Vector3(forwardX, forwardY, forwardZ), transform.Forward);
			AssertNear(Vector3.UnitY, transform.Up);
			AssertNear(Vector3.Cross(transform.Forward, transform.Up), transform.Right);
			AssertNear(new Vector3(x, y, z), transform.Translation);
			AssertNear(transform.Forward, Vector3.TransformNormal(-Vector3.UnitZ, transform.ToMatrix()));
		}

		// Also nearly along it, where the cross product is mostly a rounding error, and with an `up` that is none.
		[Theory]
		[InlineData(0, 5, 0, 0, 1, 0)]
		[InlineData(0, -5, 0, 0, 1, 0)]
		[InlineData(1e-7f, 5, 1e-7f, 0, 1, 0)]
		[InlineData(3, 5, 7, 3.0000002f, 5, 7)]
		[InlineData(0.1f, 0.2f, 0.3f, 1, 2, 3)]
		[InlineData(0, 1000, 0.5f, 0, 1, 0)]
		[InlineData(0, 5, 0, 0, 0, 0)]
		public void LookingAlongUpIsNotNaN(float x, float y, float z, float upX, float upY, float upZ)
		{
			var transform = Transform.FromXYZ(x, y, z).LookingAt(Vector3.Zero, new Vector3(upX, upY, upZ));
			AssertNear(-Vector3.Normalize(new Vector3(x, y, z)), transform.Forward);
			Assert.Equal(1, transform.Right.Length(), 1e-4f);
			Assert.Equal(1, transform.Rotation.Length(), 1e-4f);
			AssertNear(Vector3.Cross(transform.Forward, transform.Up), transform.Right);
		}

		[Fact]
		public void LookingAtItselfKeepsRotation()
		{
			var transform = Transform.FromXYZ(1, 2, 3) with { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 1) };
			Assert.Equal(transform.Rotation, transform.LookingAt(new Vector3(1, 2, 3), Vector3.UnitY).Rotation);
			Assert.Equal(transform.Rotation, transform.LookingAt(new Vector3(float.NaN), Vector3.UnitY).Rotation);

			var turned = transform;
			turned.LookAt(Vector3.Zero, Vector3.UnitY);
			Assert.Equal(transform.LookingAt(Vector3.Zero, Vector3.UnitY).Rotation, turned.Rotation);
			Assert.NotEqual(transform.Rotation, turned.Rotation);
		}

		[Fact]
		public void InPlaceRefWriteMoves()
		{
			var app = NewApp();
			var e = Spawn(app, new Transform());
			app.AddSystem((Query<Data<Transform>> q) =>
			{
				foreach (var (_, pos) in q)
					pos.Ref.Translation.X = 7;
			}).InStage(Stage.Update).Build();

			app.Update();
			Assert.Equal(7, G(app, e).X);
		}

		[Fact]
		public void ReparentMovesSubtree()
		{
			var app = NewApp();
			var world = app.GetWorld();
			var a = Spawn(app, Transform.FromXY(100, 0));
			var b = Spawn(app, Transform.FromXY(200, 0));
			var child = Spawn(app, Transform.FromXY(1, 0), a);
			var grandchild = Spawn(app, Transform.FromXY(2, 0), child);
			app.Update();
			Assert.Equal(103, G(app, grandchild).X);

			world.AddChild(b, child);
			app.Update();
			Assert.Equal(201, G(app, child).X);
			Assert.Equal(203, G(app, grandchild).X);
		}

		[Fact]
		public void ChildOfUntransformedIsRoot()
		{
			var app = NewApp();
			var world = app.GetWorld();
			var top = Spawn(app, Transform.FromXY(50, 0));
			var plain = world.Entity().ID;
			world.AddChild(top, plain);
			var child = Spawn(app, Transform.FromXY(3, 0), plain);
			var grandchild = Spawn(app, Transform.FromXY(1, 0), child);

			app.Update();
			Assert.Equal(new Vector3(3, 0, 0), G(app, child));
			Assert.Equal(new Vector3(4, 0, 0), G(app, grandchild));
		}

		[Fact]
		public void RemovedParentKeepsLocal()
		{
			var app = NewApp();
			var world = app.GetWorld();
			var parent = Spawn(app, Transform.FromXY(10, 0));
			var child = Spawn(app, Transform.FromXY(5, 0), parent);
			app.Update();
			Assert.Equal(15, G(app, child).X);

			world.RemoveChild(child);
			app.Update();
			Assert.Equal(5, G(app, child).X);
		}

		[Fact]
		public void DespawnedChildLeavesItsSiblings()
		{
			var app = NewApp();
			var world = app.GetWorld();
			var parent = Spawn(app, Transform.FromXY(10, 0));
			var first = Spawn(app, Transform.FromXY(1, 0), parent);
			var second = Spawn(app, Transform.FromXY(2, 0), parent);
			app.Update();

			world.Delete(first);
			world.Get<Transform>(parent).Translation.X = 20;
			app.Update();
			Assert.Equal(22, G(app, second).X);
		}

		private struct Extra { public int Value; }

		// The query's columns must not follow the order the components were registered in.
		[Fact]
		public void HierarchyIgnoresComponentOrder()
		{
			var world = new World();
			world.AddChild(world.Entity().ID, world.Entity().ID); // Parent and Children first
			world.Entity().Set(new GlobalTransform());
			world.Entity().Set(new Extra());
			var app = new App(world, ThreadingMode.Single).AddPlugin(new TransformPlugin());
			var parent = Spawn(app, Transform.FromXY(10, 0));
			var child = Spawn(app, Transform.FromXY(5, 0), parent);
			var grandchild = Spawn(app, Transform.FromXY(1, 0), child);
			world.Set(child, new Extra { Value = 1 });

			app.Update();
			Assert.Equal(10, G(app, parent).X);
			Assert.Equal(15, G(app, child).X);
			Assert.Equal(16, G(app, grandchild).X);
		}

		[Fact]
		public void ReadersOfTheHierarchyNeedNoOrder()
		{
			var app = NewApp();
			app.AddSystem((Query<View<Transform, Parent, Children>> _) => { }).InStage(Stage.PostUpdate).Build();
			Assert.Empty(app.FindAmbiguities());

			app.AddSystem((Query<View<GlobalTransform>> _) => { }).InStage(Stage.PostUpdate).Build();
			Assert.Equal(new[] { typeof(GlobalTransform) }, Assert.Single(app.FindAmbiguities()).Conflicts);
		}

		[Fact]
		public void NoAllocationWhenWarm()
		{
			var app = NewApp();
			for (var i = 0; i < 250; i++)
			{
				var root = Spawn(app, Transform.FromXY(i, 0));
				var child = Spawn(app, Transform.FromXY(1, 0), root);
				Spawn(app, Transform.FromXY(1, 0), child);
				Spawn(app, Transform.FromXY(2, 0), child);
			}
			Assert.Equal(0, SchedulesTests.AllocatedByWarmUpdates(app));
		}
	}
}
