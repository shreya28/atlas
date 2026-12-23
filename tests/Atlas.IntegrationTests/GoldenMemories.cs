namespace Atlas.IntegrationTests;

/// <summary>
/// The golden set for search (docs/AI_ARCHITECTURE.md §7): invented journal entries, and questions with the entries
/// that should come back. Many questions avoid the entry's own words on purpose. Nobody's real journal is in here.
/// </summary>
internal static class GoldenMemories
{
    public sealed record Entry(string Key, string Title, string Context, string Text);

    public sealed record Question(string Text, params string[] Expected);

    public static readonly IReadOnlyList<Entry> Entries =
    [
        new("dosa", "Breakfast at the corner", "Mylapore, Chennai. 3 January 2025. Home for the holidays.", "The ghee roast was as long as the table and so crisp it broke when I looked at it. Three chutneys, filter coffee, and the waiter who remembers Appa's order."),
        new("amber", "Up before the crowds", "Jaipur. 12 November 2024. Rajasthan with Meera.", "We climbed to Amber Fort at six. The mirrored hall was empty and the walls turned from grey to honey as the light came over the ridge."),
        new("lostbag", "Not a good start", "Jaipur. 10 November 2024. Rajasthan with Meera.", "My suitcase stayed in Mumbai. The airline desk gave me a form, a toothbrush and an apology. Bought a kurta in the bazaar, which I now like more than anything I packed."),
        new("camel", "Night in the dunes", "Jaisalmer. 16 November 2024. Rajasthan with Meera.", "Rode out at four on a grumpy camel called Raju. No lamps for miles. We lay on blankets and counted shooting stars until it was too cold to talk."),
        new("houseboat", "Slow water", "Alappuzha. 22 December 2023. Kerala, just us.", "The boat moved slower than the ducks. Lunch was karimeen in banana leaf, cooked by the captain. Children waved from every bank on their way home from school."),
        new("tea", "Green in every direction", "Munnar. 19 December 2023. Kerala, just us.", "Walked between the bushes with a picker called Selvi who fills twenty kilos a day. The factory smells of cut grass and biscuits. Fog came in at three and took the hills away."),
        new("kathakali", "Two hours of make-up", "Kochi. 24 December 2023. Kerala, just us.", "Came early to watch the dancers paint their faces, green for the hero. I understood nothing of the story and could not look away. The drums are still in my ears."),
        new("turtle", "The beach at midnight", "Galle. 8 March 2024. Sri Lanka.", "A volunteer with a red torch led us along the sand. She was the size of a car door and paid us no attention, digging, then dropping her eggs like ping-pong balls."),
        new("train", "Doors open all the way", "Ella. 11 March 2024. Sri Lanka.", "Seven hours from Kandy in second class, sitting in the doorway with our feet over the valleys. A man sold vadai wrapped in someone's maths homework."),
        new("fever", "Two days in bed", "Kandy. 9 March 2024. Sri Lanka.", "Temperature of 39. The guesthouse owner called a doctor who came by scooter, refused to be paid properly and left paracetamol, rehydration salts and strict orders."),
        new("sushi", "Counter for eight", "Tokyo. 2 April 2024. Japan at last.", "He placed each piece in front of us and waited until we ate it. The tuna dissolved. Nobody spoke, and it was the friendliest meal of the trip."),
        new("sakura", "Pink snow", "Kyoto. 5 April 2024. Japan at last.", "The whole canal path was petals. Office workers had spread blue sheets under the trees and were singing by noon. An old couple asked us to take their picture and then took ours."),
        new("ryokan", "Learning to sit on the floor", "Hakone. 8 April 2024. Japan at last.", "Tatami, a robe, and eleven small dishes I couldn't name. Then the hot spring outside in the dark with steam rising into the cedars."),
        new("shinkansen", "On time to the second", "Tokyo. 10 April 2024. Japan at last.", "Three hundred kilometres an hour and my coffee did not ripple. The conductor bows to an empty carriage when he leaves it."),
        new("paris", "Closed on Tuesdays", "Paris. 14 June 2022. First time in Europe.", "Of course we went to the Louvre on the one day it is shut. Sat by the river with bread and a cheese that got us moved away from a park bench."),
        new("pickpocket", "Careful on line 1", "Paris. 15 June 2022. First time in Europe.", "Someone took my wallet between two metro stops. Spent the afternoon at the police station and on hold with the bank. Cards blocked, passport safe in the hotel."),
        new("alps", "Above the clouds", "Zermatt. 20 June 2022. First time in Europe.", "The cogwheel railway climbs until your ears pop. The Matterhorn showed itself for ten minutes. I threw a snowball in June, in sandals."),
        new("gelato", "Research", "Rome. 25 June 2022. First time in Europe.", "Four scoops a day in the name of science. Pistachio should be brown, not green; an old man in Trastevere told me so and he was right."),
        new("trek", "Thorong La", "Annapurna. 21 October 2023. Nepal.", "Five thousand four hundred metres. I walked ten steps, rested, walked ten steps. Dawa carried my bag the last hour and pretended it was nothing. Cried at the prayer flags."),
        new("everestflight", "The mountain from a window", "Kathmandu. 26 October 2023. Nepal.", "A small plane at dawn, everybody on the left side. The pilot let each of us stand behind him for a moment. So that is the top of the world."),
        new("rafting", "Everyone fell in", "Rishikesh. 3 May 2023. Boys' weekend.", "Sixteen kilometres of white water. Karthik went over at the rapid called Roller Coaster and came up laughing without his glasses."),
        new("aarti", "Lamps on the river", "Varanasi. 2 February 2023. With Paati.", "Paati had waited sixty years for this. She held my arm on the steps, and when the priests lifted the fire she said every word with them."),
        new("scuba", "Breathing underwater", "Havelock. 18 January 2023. Andaman.", "The first minute is panic, the second is silence. A clownfish defended its anemone against me. The coral at eleven metres was more purple than in any photo."),
        new("storm", "Stuck", "Port Blair. 21 January 2023. Andaman.", "All ferries cancelled, wind bending the palms flat. We played cards with six strangers for two days and now have a group chat with them."),
        new("souk", "The price of a rug", "Marrakesh. 9 February 2025. Morocco.", "He said four thousand, I said eight hundred, we drank mint tea. An hour later I owned a carpet I had not wanted and we were both delighted."),
        new("sahara", "Silence", "Merzouga. 12 February 2025. Morocco.", "Sand so fine it squeaks. Slept in a tent under wool that smelled of goat, woke to a line of orange on every crest."),
        new("newyork", "Forty blocks", "New York. 30 December 2024. Visiting Anu.", "Walked from Anu's flat to the bottom of the island in the snow. A bagel, a pretzel, a slice, another slice. She has an accent now and denies it."),
        new("proposal", "She said yes", "Udaipur. 18 November 2024. Rajasthan with Meera.", "I had the ring in my sock for a week. The boatman stopped in the middle of the lake without being asked. Meera laughed, then cried, then asked if I had been limping because of the sock."),
        new("monsoon", "It did not stop", "Cherrapunji. 14 July 2023. Meghalaya.", "The wettest place on earth keeps its promise. We walked down three thousand steps to a bridge grown out of living tree roots, wet to the bones and very happy."),
        new("tiger", "Eleven seconds", "Ranthambore. 14 November 2024. Rajasthan with Meera.", "Three drives with nothing but deer. On the last, she stepped out of the grass, looked at the jeep as if we were late, and crossed the track."),
        new("museum", "Rice and rebellion", "Ho Chi Minh City. 6 August 2024. Vietnam.", "The war museum is hard to leave and harder to talk about. Sat outside for a long time. A schoolboy practised his English on us, which helped."),
        new("motorbike", "Over the pass", "Hoi An. 9 August 2024. Vietnam.", "Rented two scooters and took the Hai Van road. Sea on one side, jungle on the other, a buffalo in the middle. Ran out of petrol exactly in front of a noodle shop."),
    ];

    public static readonly IReadOnlyList<Question> Questions =
    [
        new("crispy dosa and filter coffee", "dosa"),
        new("south Indian breakfast", "dosa"),
        new("Amber Fort at sunrise", "amber"),
        new("when the airline lost my luggage", "lostbag"),
        new("sleeping in the desert under the stars", "camel", "sahara"),
        new("boat ride in the backwaters", "houseboat"),
        new("tea plantation in the mist", "tea"),
        new("traditional dance performance", "kathakali"),
        new("sea turtle laying eggs", "turtle"),
        new("scenic railway journey", "train", "alps", "shinkansen"),
        new("the time I was ill and needed a doctor", "fever"),
        new("best Japanese food", "sushi", "ryokan"),
        new("cherry blossoms", "sakura"),
        new("bathing in a hot spring", "ryokan"),
        new("fast trains in Japan", "shinkansen"),
        new("my money was stolen", "pickpocket"),
        new("snow in the mountains", "alps", "trek"),
        new("Italian ice cream", "gelato"),
        new("the hardest hike I have done", "trek"),
        new("seeing Mount Everest", "everestflight"),
        new("white water rafting", "rafting"),
        new("grandmother's pilgrimage to the Ganges", "aarti"),
        new("diving with fish and coral", "scuba"),
        new("bad weather, ferries not running", "storm"),
        new("bargaining for a carpet", "souk"),
        new("visiting a friend in America in winter", "newyork"),
        new("the day we got engaged", "proposal"),
        new("bridge made of roots in the rain", "monsoon"),
        new("wildlife safari", "tiger"),
        new("sad history of the war", "museum"),
        new("riding a scooter along the coast", "motorbike"),
        new("what did we do in Kerala in December", "houseboat", "tea", "kathakali"),
    ];

    /// <summary>About nothing in the journal: these should find nothing by meaning.</summary>
    public static readonly IReadOnlyList<string> Unrelated =
        ["quarterly tax return deadline", "how to install a printer driver", "cricket world cup final score", "python list comprehension", "mortgage interest rates"];
}
