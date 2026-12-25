# Voice lines

Made by `tools/voices/make.py` from `tools/voices/lines.json`. Change that file, not this one.

Every moment can have up to **20 recordings** for each character. One is enough. The game picks one at random and never the same one twice in a row. A moment without a recording keeps the game's own voice, so nobody has to do all of them. The words are only suggestions.

| Character | Suggested lines | The most important ones |
| --- | --- | --- |
| Timmy 1 | 52 | 28 |
| Timmy 2 | 52 | 28 |
| Timmy 3 | 52 | 28 |
| Timmy 4 | 52 | 28 |
| Warden 1 | 48 | 24 |
| Warden 2 | 48 | 24 |
| Warden 3 | 48 | 24 |
| Breaker 1 | 48 | 24 |
| Breaker 2 | 48 | 24 |
| Breaker 3 | 48 | 24 |
| Magpie 1 | 52 | 28 |
| Magpie 2 | 52 | 28 |
| Stalker | 31 | 21 |
| The guide | 36 | 26 |

## What can be recorded

| Moment | When it plays | Good number | Who |
| --- | --- | --- | --- |
| **Gets hit** (`pain`) | A bullet or a blow hits him. Plays more than anything else, so more takes help. | 6 | Timmy, Warden, Breaker, Magpie, Stalker |
| **Dies** (`death`) | His last words. Cuts off anything else he says. | 3 | Timmy, Warden, Breaker, Magpie, Stalker |
| Dazed (`stunned`) | A blow to the head or a flash has knocked him silly. | 2 | Timmy, Warden, Breaker, Magpie, Stalker |
| Something breaks (`broken`) | A joint, his back or his neck breaks, or a part comes off. | 2 | Timmy, Warden, Breaker, Magpie, Stalker |
| Stabbed or cut (`cut`) | A blade goes in. | 2 | Timmy, Warden, Breaker, Magpie, Stalker |
| **Sees an enemy** (`spotted`) | He notices a player or another squad and the fight starts. | 3 | Timmy, Warden, Breaker, Magpie |
| **While fighting** (`fight`) | Now and then during a fight. One of the squad at a time. | 5 | Timmy, Warden, Breaker, Magpie |
| Under fire (`suppressed`) | Bullets fly past close by. | 3 | Timmy, Warden, Breaker, Magpie |
| Reloads (`reload`) | He puts in a new magazine. | 3 | Timmy, Warden, Breaker, Magpie |
| Loses his gun (`lost-gun`) | The gun falls or is knocked out of his hands. | 2 | Timmy, Warden, Breaker, Magpie, Stalker |
| **A friend falls** (`friend-down`) | Somebody in his own squad has just been killed near him. | 3 | Timmy, Warden, Breaker, Magpie |
| Brings somebody down (`got-one`) | He has just put a player on the ground. | 2 | Timmy, Warden, Breaker, Magpie, Stalker |
| **Runs away** (`run`) | He gets frightened and runs. | 4 | Timmy, Magpie |
| Comes to help (`help`) | Another one of the squad is fighting, and he moves in from the side. | 2 | Warden, Breaker |
| **Walks around** (`wander`) | Nothing is going on. About every half minute, one of them talks. Longer lines are fine here. | 4 | Timmy, Warden, Breaker, Magpie |
| Lines up at a door (`door`) | They take their places at a closed door. Quiet. | 2 | Timmy, Warden, Breaker, Magpie |
| Hears something (`noise`) | They hear a sound behind the door, and then shoot through it. | 2 | Timmy, Magpie |
| Goes in (`breach`) | The door is open, and they go in. | 2 | Timmy, Warden, Breaker, Magpie |
| The room is empty (`clear`) | They are through the door and nobody is there. | 2 | Timmy, Warden, Breaker, Magpie |
| **Follows somebody** (`stalk`) | He is close, and the player does not know. Whisper. This is the only warning they get. | 6 | Stalker |
| **Strikes** (`strike`) | He comes out and starts to shoot. | 3 | Stalker |
| **Is seen** (`seen`) | Somebody looks right at him, and he runs. | 3 | Stalker |
| Calls somebody over (`near`) | A player stands near him and has not waved yet. | 3 | The guide |
| **Says hello** (`hello`) | Somebody waves at him, and the choices open. He waves back. | 3 | The guide |
| **Starts the lesson** (`show-you`) | They ask how to revive a friend. Right after this he punches himself in the head and falls over. | 2 | The guide |
| **Asks to be hit** (`beat-me`) | He lies on the ground and says one of these every few seconds until he is up again. | 5 | The guide |
| Nearly awake (`almost`) | More than half of the stars are gone. Once per lesson. | 2 | The guide |
| **Is awake again** (`awake`) | He gets up. The lesson worked. | 2 | The guide |
| Nobody helped (`gave-up`) | Two minutes went by and nobody woke him up. | 2 | The guide |
| **Is shot in the lesson** (`dont-shoot`) | Somebody shoots him while he lies there. | 3 | The guide |
| **Is cut in the lesson** (`dont-cut`) | Somebody uses a blade on him while he lies there. | 3 | The guide |
| Is hit for no reason (`ow`) | Somebody hits, shoots or cuts him while he just stands there. | 3 | The guide |
| **God** (`god`) | They pick "God". He puts a hand on his heart. | 1 | The guide |
| **Offers his shirt** (`shirt`) | They like his shirt. He has just pulled it off and holds it out to them. | 2 | The guide |
| **What shirt?** (`huh`) | They say "Nice shirt", but he is not wearing one any more. | 2 | The guide |
| **Says goodbye** (`goodbye`) | They pick "Goodbye". He waves. | 3 | The guide |

## Timmy

Scared beginners. They talk too much, panic at every sound and hold the trigger down.

- **Timmy 1:** The one who thinks he is in charge. Bossy, until something moves.
- **Timmy 2:** Cheerful and hopeful. Sure that it will go well this time.
- **Timmy 3:** Complains about everything: his feet, the smell, the pay.
- **Timmy 4:** Quiet and jumpy. Whispers, then suddenly screams.

**Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.

1. Ow!
2. Ow, ow, ow!
3. That really hurt!
4. Not the bun!
5. (a yelp)
6. I'm hit! I'm hit!

**Dies.** His last words. Cuts off anything else he says.

1. Tell my mom... I was brave...
2. I didn't even want to come...
3. (a long, silly death scream)

**Dazed.** A blow to the head or a flash has knocked him silly.

1. Why are there two of you?
2. Is it bedtime?

**Something breaks.** A joint, his back or his neck breaks, or a part comes off.

1. That's not supposed to bend!
2. I need that part!

**Stabbed or cut.** A blade goes in.

1. He's slicing me!
2. I'm not sandwich meat!

**Sees an enemy.** He notices a player or another squad and the fight starts.

1. There! There! There!
2. Somebody's here!
3. Oh no, a real one!

**While fighting.** Now and then during a fight. One of the squad at a time.

1. Am I hitting anything?
2. Take that! And that!
3. Why won't he fall over?
4. I'm doing it! I'm doing it!
5. Go away, go away!

**Under fire.** Bullets fly past close by.

1. Stop shooting at me!
2. I want to go home!
3. They're everywhere!

**Reloads.** He puts in a new magazine.

1. It's empty! Again!
2. How does this go in?
3. Wait, wait, not yet!

**Loses his gun.** The gun falls or is knocked out of his hands.

1. Where did it go?
2. Time out! I dropped it!

**A friend falls.** Somebody in his own squad has just been killed near him.

1. Timmy! No!
2. They got Timmy! The other one!
3. Is he sleeping?

**Brings somebody down.** He has just put a player on the ground.

1. I got one! Did you see that?
2. Sorry! Sorry!

**Runs away.** He gets frightened and runs.

1. Run! Run! Run!
2. Nope, nope, nope!
3. Every Timmy for himself!
4. (a long scream while running)

**Walks around.** Nothing is going on. About every half minute, one of them talks. Longer lines are fine here.

1. Are we lost? I think we're lost.
2. Does anybody else smell mustard?
3. My mom packed me two magazines.
4. I spy with my little eye... a wall.

**Lines up at a door.** They take their places at a closed door. Quiet.

1. You open it. No, you open it.
2. Okay, on three. Is it three or go?

**Hears something.** They hear a sound behind the door, and then shoot through it.

1. What was that? Shoot it!
2. Something's in there!

**Goes in.** The door is open, and they go in.

1. Go, go... you go!
2. Please be empty, please be empty!

**The room is empty.** They are through the door and nobody is there.

1. We did it! We beat the room!
2. Clear! I think. Is it?


## Warden

Trained guards. Calm, short, over the radio. They never shout without a reason.

- **Warden 1:** The leader. Gives orders in as few words as possible.
- **Warden 2:** Dry and bored. Has done this a hundred times.
- **Warden 3:** By the book. Reports everything.

**Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.

1. (a short grunt)
2. Hit.
3. I'm hit.
4. (breath through the teeth)
5. Still up.
6. Took one.

**Dies.** His last words. Cuts off anything else he says.

1. Man down...
2. Hold... the line...
3. (a last breath)

**Dazed.** A blow to the head or a flash has knocked him silly.

1. Can't... focus.
2. Give me a second.

**Something breaks.** A joint, his back or his neck breaks, or a part comes off.

1. I'm out of action.
2. Can't move.

**Stabbed or cut.** A blade goes in.

1. Blade! He's got a blade!
2. (a sharp gasp)

**Sees an enemy.** He notices a player or another squad and the fight starts.

1. Contact.
2. Target, front.
3. Eyes on.

**While fighting.** Now and then during a fight. One of the squad at a time.

1. Keep pressure on.
2. Watch your fire.
3. He's moving.
4. Cover left.
5. Steady.

**Under fire.** Bullets fly past close by.

1. Taking fire.
2. Pinned.
3. Stay low.

**Reloads.** He puts in a new magazine.

1. Reloading.
2. Changing mags.
3. Cover me.

**Loses his gun.** The gun falls or is knocked out of his hands.

1. Weapon down.
2. Lost my rifle.

**A friend falls.** Somebody in his own squad has just been killed near him.

1. Man down.
2. We lost one.
3. Close the gap.

**Brings somebody down.** He has just put a player on the ground.

1. Target down.
2. One down.

**Comes to help.** Another one of the squad is fighting, and he moves in from the side.

1. Moving up on the flank.
2. On my way.

**Walks around.** Nothing is going on. About every half minute, one of them talks. Longer lines are fine here.

1. Nothing here.
2. Keep moving.
3. Check your corners.
4. Quiet. Too quiet.

**Lines up at a door.** They take their places at a closed door. Quiet.

1. Stack up.
2. On the door.

**Goes in.** The door is open, and they go in.

1. Go.
2. Entering.

**The room is empty.** They are through the door and nobody is there.

1. Clear.
2. Room secure.


## Breaker

They kick the door in and enjoy it. Loud, rough, in gas masks.

- **Breaker 1:** The loud one. Every sentence is a battle cry.
- **Breaker 2:** Laughs at everything, also when he is hit.
- **Breaker 3:** Deep and slow. Says little, means all of it.

**Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.

1. (an angry growl)
2. Is that all?
3. Do it again!
4. (a roar)
5. That tickles!
6. You'll pay for that!

**Dies.** His last words. Cuts off anything else he says.

1. Worth it...
2. (a roar that fades out)
3. See you... in the grill...

**Dazed.** A blow to the head or a flash has knocked him silly.

1. Whoa. Good one.
2. Who turned the room?

**Something breaks.** A joint, his back or his neck breaks, or a part comes off.

1. I've got more where that came from!
2. (a loud scream of rage)

**Stabbed or cut.** A blade goes in.

1. Mine's bigger!
2. Get that out of me!

**Sees an enemy.** He notices a player or another squad and the fight starts.

1. Found one!
2. Fresh meat!
3. Get him!

**While fighting.** Now and then during a fight. One of the squad at a time.

1. Come on out!
2. Push! Push!
3. Is that the best you've got?
4. Louder!
5. Nowhere to run!

**Under fire.** Bullets fly past close by.

1. You missed!
2. More! More!
3. Now I'm awake!

**Reloads.** He puts in a new magazine.

1. Don't go anywhere!
2. Seconds!
3. Feeding her!

**Loses his gun.** The gun falls or is knocked out of his hands.

1. I don't need it!
2. Fists, then!

**A friend falls.** Somebody in his own squad has just been killed near him.

1. You'll pay for him!
2. He was my favorite!
3. One less to share with!

**Brings somebody down.** He has just put a player on the ground.

1. Next!
2. Stay down!

**Comes to help.** Another one of the squad is fighting, and he moves in from the side.

1. Leave some for me!
2. Coming in!

**Walks around.** Nothing is going on. About every half minute, one of them talks. Longer lines are fine here.

1. I'm bored. Find me a door.
2. Who wants to bet on the next room?
3. This place needs more holes.
4. Anybody home?

**Lines up at a door.** They take their places at a closed door. Quiet.

1. Ooh, a door!
2. Stand back.

**Goes in.** The door is open, and they go in.

1. Knock knock!
2. Party time!

**The room is empty.** They are through the door and nobody is there.

1. Boring!
2. Nobody? Come on!


## Magpie

Two thieves. They are here for the loot and argue about it.

- **Magpie 1:** The greedy one. Already counting the money.
- **Magpie 2:** The nervous one. Wants to go home with what they have.

**Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.

1. Ow! Hey!
2. Watch the merchandise!
3. (a squeal)
4. Not my good side!
5. Ow! Rude!
6. I'm leaking!

**Dies.** His last words. Cuts off anything else he says.

1. My loot...
2. Split it... without me...
3. Oh, come on...

**Dazed.** A blow to the head or a flash has knocked him silly.

1. I see coins...
2. What day is it?

**Something breaks.** A joint, his back or his neck breaks, or a part comes off.

1. That was expensive!
2. Put it back! Put it back!

**Stabbed or cut.** A blade goes in.

1. Hey! That's stealing... from me!
2. Take it out! Take it out!

**Sees an enemy.** He notices a player or another squad and the fight starts.

1. Company!
2. He's got nice stuff!
3. Somebody's after our loot!

**While fighting.** Now and then during a fight. One of the squad at a time.

1. Don't hit his backpack!
2. I call the gun!
3. Just give us your things!
4. You go first!
5. This wasn't the plan!

**Under fire.** Bullets fly past close by.

1. Nothing's worth this!
2. Heads down!
3. He's wasting good bullets!

**Reloads.** He puts in a new magazine.

1. That was my good mag!
2. Cover me, cover me!
3. Reloading, don't look!

**Loses his gun.** The gun falls or is knocked out of his hands.

1. That was mine!
2. Nobody touch that!

**A friend falls.** Somebody in his own squad has just been killed near him.

1. More for me... I mean, no!
2. Partner? Partner!
3. Who gets his half?

**Brings somebody down.** He has just put a player on the ground.

1. Dibs!
2. Check his pockets!

**Runs away.** He gets frightened and runs.

1. Time to go!
2. Leave it! Leave it!
3. I'm too rich to die!
4. Back to the van!

**Walks around.** Nothing is going on. About every half minute, one of them talks. Longer lines are fine here.

1. Ooh, is that worth something?
2. Sixty for me, forty for you.
3. Check behind the crates.
4. One more room. Just one more.

**Lines up at a door.** They take their places at a closed door. Quiet.

1. Shh. I'll listen.
2. Whatever's in there, I saw it first.

**Hears something.** They hear a sound behind the door, and then shoot through it.

1. That's not a chest!
2. Somebody's in there with our stuff!

**Goes in.** The door is open, and they go in.

1. Grab everything!
2. In and out, in and out!

**The room is empty.** They are through the door and nobody is there.

1. Clear. Start looking.
2. Finders keepers.


## Stalker

Alone. Follows people, strikes from behind and runs when he is seen. Mostly whispers.

**Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.

1. (a quiet hiss)
2. (a held-back groan)
3. Tch.
4. (a sharp breath)
5. Lucky.
6. (a low growl)

**Dies.** His last words. Cuts off anything else he says.

1. You... saw me...
2. (a long breath out)
3. Well done...

**Dazed.** A blow to the head or a flash has knocked him silly.

1. (a confused mumble)
2. Where...?

**Something breaks.** A joint, his back or his neck breaks, or a part comes off.

1. (a muffled scream)
2. No... no...

**Stabbed or cut.** A blade goes in.

1. (a sharp hiss)
2. Close. I like it.

**Loses his gun.** The gun falls or is knocked out of his hands.

1. (an annoyed breath)
2. No matter.

**Brings somebody down.** He has just put a player on the ground.

1. Sleep.
2. That was easy.

**Follows somebody.** He is close, and the player does not know. Whisper. This is the only warning they get.

1. I can hear you breathing.
2. Don't turn around.
3. (a quiet laugh)
4. So close...
5. You left the door open.
6. (humming, very soft)

**Strikes.** He comes out and starts to shoot.

1. Behind you.
2. Now.
3. Found you.

**Is seen.** Somebody looks right at him, and he runs.

1. Not yet...
2. You weren't supposed to look!
3. Another time.


## The guide

The friendly one in the Hub who shows new players how to revive their friends. Talks to one person, right in front of him.

**Calls somebody over.** A player stands near him and has not waved yet.

1. Hey, over here! Wave at me!
2. You look like you have questions. Wave at me!
3. Psst! New here? Wave!

**Says hello.** Somebody waves at him, and the choices open. He waves back.

1. Hey! What do you want to know?
2. Hi there! What's up?
3. Good to see you! Need anything?

**Starts the lesson.** They ask how to revive a friend. Right after this he punches himself in the head and falls over.

1. Like this.
2. Like this!

**Asks to be hit.** He lies on the ground and says one of these every few seconds until he is up again.

1. Now beat me up until I wake up!
2. Come on, hit me!
3. Keep hitting me! Fists, a hammer, anything blunt!
4. Harder! I can take it!
5. See the stars? Knock them all out!

**Nearly awake.** More than half of the stars are gone. Once per lesson.

1. Almost! A little more!
2. Yes! Keep going!

**Is awake again.** He gets up. The lesson worked.

1. I'm up! That's how you revive your friends.
2. There we go! Do that when a friend goes down.

**Nobody helped.** Two minutes went by and nobody woke him up.

1. Fine, I'll get up by myself.
2. Remind me not to go into the tubes with you.

**Is shot in the lesson.** Somebody shoots him while he lies there.

1. No, don't! Don't shoot me!
2. Not with a gun! Hit me!
3. Bullets don't wake people up!

**Is cut in the lesson.** Somebody uses a blade on him while he lies there.

1. No, don't cut me!
2. Blunt! I said blunt!
3. Put the knife away!

**Is hit for no reason.** Somebody hits, shoots or cuts him while he just stands there.

1. Hey! What was that for?
2. Ow! I'm on your side!
3. Save it for the sosigs!

**God.** They pick "God". He puts a hand on his heart.

1. Did you know the only thing God wants is your heart?

**Offers his shirt.** They like his shirt. He has just pulled it off and holds it out to them.

1. Here. You want it?
2. Take it! You want it?

**What shirt?.** They say "Nice shirt", but he is not wearing one any more.

1. Huh?
2. Huh? What shirt?

**Says goodbye.** They pick "Goodbye". He waves.

1. See you!
2. Take care out there!
3. God bless!
