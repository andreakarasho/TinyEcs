using System.Collections.Generic;
using System.Linq;
using TinyEcs;
using TinyEcs.Bevy;
using Xunit;

namespace TinyEcs.Tests
{
	using Stage = TinyEcs.Bevy.Stage;

	public class ShuffleSeedTests
	{
		private enum Screen { A, B }

		// 12 systems: "0".."9" free, "first" before a set holding "last".
		private static List<string> Order(int? seed, bool transition = false)
		{
			var app = new App(new World(), ThreadingMode.Single) { ShuffleSeed = seed };
			var ran = new List<string>();
			var late = new SystemSet("late");
			app.AddState(Screen.A);

			void Add(string name, System.Func<ISystemConfigurator, ISystemConfigurator> configure)
			{
				var selector = app.AddSystem(() => ran.Add(name));
				configure(transition ? selector.OnEnter(Screen.B) : selector.InStage(Stage.Update)).Build();
			}

			Add("last", s => s.InSet(late));
			for (var i = 0; i < 10; i++)
				Add(i.ToString(), s => s);
			Add("first", s => s.Before(late));
			if (transition)
				app.AddSystem((ResMut<NextState<Screen>> next) => next.Value.Set(Screen.B)).InStage(Stage.First).Build();

			app.Update();
			return ran;
		}

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void EverySeedKeepsTheDeclaredOrderingAndChangesTheRest(bool transition)
		{
			var declared = Order(null, transition);
			var orders = Enumerable.Range(0, 20).Select(seed => Order(seed, transition)).ToList();

			foreach (var order in orders)
			{
				Assert.Equal(declared.Order(), order.Order());
				Assert.True(order.IndexOf("first") < order.IndexOf("last"));
			}
			Assert.True(orders.Select(o => string.Join(",", o)).Distinct().Count() > 10);
		}

		[Fact]
		public void TheSameSeedGivesTheSameOrder()
			=> Assert.Equal(Order(42), Order(42));

		[Fact]
		public void WithoutASeedTheOrderIsTheDeclaredOne()
			=> Assert.Equal("first,last,0,1,2,3,4,5,6,7,8,9", string.Join(",", Order(null)));
	}
}
