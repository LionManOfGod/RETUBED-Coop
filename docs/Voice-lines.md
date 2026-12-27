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
| Berserker | 37 | 29 |
| Sniper | 42 | 29 |
| The guide | 34 | 27 |

## What can be recorded

| Moment | When it plays | Good number | Who |
| --- | --- | --- | --- |
| **Gets hit** (`pain`) | A bullet or a blow hits him. Plays more than anything else, so more takes help. | 6 | Timmy, Warden, Breaker, Magpie, Stalker, Berserker, Sniper |
| **Dies** (`death`) | His last words. Cuts off anything else he says. | 3 | Timmy, Warden, Breaker, Magpie, Stalker, Berserker, Sniper |
| Dazed (`stunned`) | A blow to the head or a flash has knocked him silly. | 2 | Timmy, Warden, Breaker, Magpie, Stalker, Berserker, Sniper |
| Something breaks (`broken`) | A joint, his back or his neck breaks, or a part comes off. | 2 | Timmy, Warden, Breaker, Magpie, Stalker, Berserker, Sniper |
| Stabbed or cut (`cut`) | A blade goes in. | 2 | Timmy, Warden, Breaker, Magpie, Stalker, Berserker, Sniper |
| **Sees an enemy** (`spotted`) | He notices a player or another squad and the fight starts. | 3 | Timmy, Warden, Breaker, Magpie, Berserker, Sniper |
| **While fighting** (`fight`) | Now and then during a fight. One of the squad at a time. | 5 | Timmy, Warden, Breaker, Magpie, Berserker, Sniper |
| Under fire (`suppressed`) | Bullets fly past close by. | 3 | Timmy, Warden, Breaker, Magpie |
| Reloads (`reload`) | He puts in a new magazine. | 3 | Timmy, Warden, Breaker, Magpie, Sniper |
| Loses his gun (`lost-gun`) | The gun falls or is knocked out of his hands. | 2 | Timmy, Warden, Breaker, Magpie, Stalker, Sniper |
| **A friend falls** (`friend-down`) | Somebody in his own squad has just been killed near him. | 3 | Timmy, Warden, Breaker, Magpie, Berserker, Sniper |
| Brings somebody down (`got-one`) | He has just put a player on the ground. | 2 | Timmy, Warden, Breaker, Magpie, Stalker, Berserker, Sniper |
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
| **Charges** (`charge`) | He runs straight at somebody with his fists up. This is the warning to get out of his way. | 5 | Berserker |
| **Catches his breath** (`tired`) | He missed, ran into a wall or was hit in the legs. Now is the time to shoot him. | 4 | Berserker |
| **Aims** (`aim`) | His red laser is on somebody, and he shoots a second later. Quiet and slow. | 5 | Sniper |
| **Somebody gets close** (`close`) | A player is right beside him. He stops aiming and leaves. | 4 | Sniper |
| **Says hello** (`hello`) | Somebody waves at him, and the choices open. He waves back. | 3 | The guide |
| **Starts the lesson** (`show-you`) | They ask how to revive a friend. Right after this he punches himself in the head and falls over. | 2 | The guide |
| **Asks to be hit** (`beat-me`) | He lies on the ground and says one of these every few seconds until he is up again. | 5 | The guide |
| Nearly awake (`almost`) | More than half of the stars are gone. Once per lesson. | 2 | The guide |
| **Is awake again** (`awake`) | He gets up. The lesson worked. | 2 | The guide |
| Nobody helped (`gave-up`) | Nobody hit him for twenty seconds, so he gets up by himself. | 2 | The guide |
| **Is shot in the lesson** (`dont-shoot`) | Somebody shoots him while he lies there. | 3 | The guide |
| **Is cut in the lesson** (`dont-cut`) | Somebody uses a blade on him while he lies there. | 3 | The guide |
| Is hit for no reason (`ow`) | Somebody hits, shoots or cuts him while he just stands there. | 3 | The guide |
| **God** (`god`) | They pick "God". He puts a hand on his heart. | 1 | The guide |
| **Offers his shirt** (`shirt`) | They like his shirt. He has just pulled it off and holds it out to them. | 2 | The guide |
| **What shirt?** (`huh`) | They say "Nice shirt", but he is not wearing one any more. | 2 | The guide |
| **Custom clothes** (`clothes`) | They ask how to get custom clothes. He turns around and points at the menu beside the mirror. | 1 | The guide |
| **Says goodbye** (`goodbye`) | They pick "Goodbye". He waves. | 3 | The guide |

## Timmy

Scared beginners. They talk too much, panic at every sound and hold the trigger down.

### Timmy 1

The one who thinks he is in charge. Bossy, until something moves.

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

### Timmy 2

Cheerful and hopeful. Sure that it will go well this time.

**Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.

1. Oof! Still smiling!
2. Ooh! That's a big one!
3. I'm okay! I'm okay!
4. (a hiccup, then a giggle)
5. Ouch! Good shot, though!
6. Just a little mustard!

**Dies.** His last words. Cuts off anything else he says.

1. Best day... ever...
2. I think... I nearly won...
3. Somebody... feed my goldfish...

**Dazed.** A blow to the head or a flash has knocked him silly.

1. Ooh, pretty lights!
2. Hello, little birdies!

**Something breaks.** A joint, his back or his neck breaks, or a part comes off.

1. Grandma can sew that back!
2. Ooh! I didn't know it did that!

**Stabbed or cut.** A blade goes in.

1. Oh! That's a very sharp hug!
2. Wow, cold! Cold, cold!

**Sees an enemy.** He notices a player or another squad and the fight starts.

1. Oh, hi! I mean, bang!
2. Yay, it's starting!
3. Look, team! A visitor!

**While fighting.** Now and then during a fight. One of the squad at a time.

1. We're so good at this!
2. Nearly got him that time!
3. Go, team Timmy!
4. This is my lucky sock day!
5. Good try, me!

**Under fire.** Bullets fly past close by.

1. Missed me! Thank you!
2. Ooh, they whistle!
3. Lucky sock, lucky sock!

**Reloads.** He puts in a new magazine.

1. All gone! More, please!
2. New bullets! I love new bullets!
3. This one's the lucky one!

**Loses his gun.** The gun falls or is knocked out of his hands.

1. Whoops! Butterfingers!
2. It'll come back! It always does!

**A friend falls.** Somebody in his own squad has just been killed near him.

1. You did great, buddy!
2. He can have my sticker!
3. Don't worry, we'll win it for you!

**Brings somebody down.** He has just put a player on the ground.

1. Grandma will be so proud!
2. Yay! Good game! Good game!

**Runs away.** He gets frightened and runs.

1. We're winning... over there!
2. Happy thoughts! Happy thoughts!
3. It's just a little jog!
4. Don't fail me now, lucky sock!

**Walks around.** Nothing is going on. About every half minute, one of them talks. Longer lines are fine here.

1. I've got a really good feeling about today.
2. When we win, I'm buying everybody a balloon.
3. I wore my lucky sock. Just the one.
4. We only lost nine times. Ten is our number!

**Lines up at a door.** They take their places at a closed door. Quiet.

1. Ooh, maybe it's a surprise party.
2. Lucky sock says this is the good one.

**Hears something.** They hear a sound behind the door, and then shoot through it.

1. Someone's home! Say hello, everybody!
2. Ooh, I heard a friend! Fire!

**Goes in.** The door is open, and they go in.

1. Here we go! Big smiles!
2. Hello, room! It's us!

**The room is empty.** They are through the door and nobody is there.

1. Nobody here! That's a win!
2. Empty! Sticker for everybody!

### Timmy 3

Complains about everything: his feet, the smell, the pay.

**Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.

1. Oh, great. Just great.
2. Right in my bad side!
3. I just washed this!
4. (a long, fed-up groan)
5. They don't pay me for this!
6. Ow! And my feet hurt too!

**Dies.** His last words. Cuts off anything else he says.

1. They still... owe me... for Tuesday...
2. Finally... I can sit down...
3. Worst job... I ever had...

**Dazed.** A blow to the head or a flash has knocked him silly.

1. Now my head hurts as well.
2. Stop spinning. I hate spinning.

**Something breaks.** A joint, his back or his neck breaks, or a part comes off.

1. Oh, now that's broken too!
2. And who's paying for this?

**Stabbed or cut.** A blade goes in.

1. That knife isn't even clean!
2. You put a hole in my good shirt!

**Sees an enemy.** He notices a player or another squad and the fight starts.

1. Oh, not now!
2. I was about to sit down!
3. Ugh. There's one.

**While fighting.** Now and then during a fight. One of the squad at a time.

1. This gun smells funny!
2. Too loud! It's all too loud!
3. Can we do this sitting down?
4. I want a raise!
5. My finger's getting tired!

**Under fire.** Bullets fly past close by.

1. Do you mind?
2. That was nearly my ear!
3. I'm telling the boss about this!

**Reloads.** He puts in a new magazine.

1. Empty. Of course it's empty.
2. Who packed these? They're all sticky!
3. Now I have to reload. Typical.

**Loses his gun.** The gun falls or is knocked out of his hands.

1. Now I have to bend down!
2. Fine! It was too heavy anyway!

**A friend falls.** Somebody in his own squad has just been killed near him.

1. Great, now I carry his bag!
2. He gets to lie down?
3. Now who do I complain to?

**Brings somebody down.** He has just put a player on the ground.

1. Do I get paid extra for that?
2. There. Can I sit down now?

**Runs away.** He gets frightened and runs.

1. That's it, I quit!
2. Not in these boots!
3. I don't get paid to stay!
4. Ow, my feet! Ow, my feet!

**Walks around.** Nothing is going on. About every half minute, one of them talks. Longer lines are fine here.

1. These boots are two sizes too small.
2. It smells like old onions in here.
3. They pay us in ketchup. I don't even like ketchup.
4. Is it lunch yet? It should be lunch.

**Lines up at a door.** They take their places at a closed door. Quiet.

1. Why do I always stand on the smelly side?
2. Another door. My feet are killing me.

**Hears something.** They hear a sound behind the door, and then shoot through it.

1. Oi! Keep it down in there!
2. Somebody's making a racket. Make it stop!

**Goes in.** The door is open, and they go in.

1. Fine, fine, I'm going!
2. This had better have a chair!

**The room is empty.** They are through the door and nobody is there.

1. All that, and it's empty!
2. Nobody. And no chair, either.

### Timmy 4

Quiet and jumpy. Whispers, then suddenly screams.

**Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.

1. (a tiny squeak)
2. Eep!
3. It got me... IT GOT ME!
4. Oh. Oh no. OH NO!
5. Mustard... that's MY mustard!
6. Please don't... OW!

**Dies.** His last words. Cuts off anything else he says.

1. It's... so quiet now...
2. It was... the shadows...
3. Shh... I'm hiding...

**Dazed.** A blow to the head or a flash has knocked him silly.

1. Who said that? Was that me?
2. The walls are whispering...

**Something breaks.** A joint, his back or his neck breaks, or a part comes off.

1. Something snapped... I SNAPPED!
2. I heard a crack... I AM THE CRACK!

**Stabbed or cut.** A blade goes in.

1. It's in me... IT'S IN ME!
2. Cold... sharp... GET IT OUT!

**Sees an enemy.** He notices a player or another squad and the fight starts.

1. Um... guys? GUYS!
2. It moved. IT MOVED!
3. He's looking at me!

**While fighting.** Now and then during a fight. One of the squad at a time.

1. Don't look at me, don't look at me!
2. Is it dead? IT'S NOT DEAD!
3. My eyes are closed!
4. Shh... shh... AAAH!
5. I can't stop squeezing!

**Under fire.** Bullets fly past close by.

1. I'm small. I'm very small.
2. Too close! TOO CLOSE!
3. (a whimper with chattering teeth)

**Reloads.** He puts in a new magazine.

1. Click? Why did it go CLICK?
2. Um... mine stopped working...
3. New bullets... shaky hands...

**Loses his gun.** The gun falls or is knocked out of his hands.

1. It jumped! It JUMPED!
2. Um... I don't have a gun anymore...

**A friend falls.** Somebody in his own squad has just been killed near him.

1. He stopped talking... WHY DID HE STOP?
2. I'm next. I'm next, aren't I?
3. Wake up... please... WAKE UP!

**Brings somebody down.** He has just put a player on the ground.

1. He fell... HE FELL! I only blinked!
2. Is he pretending? He's pretending.

**Runs away.** He gets frightened and runs.

1. (fast, squeaky breathing)
2. Don't follow me! DON'T FOLLOW ME!
3. Hide... hide... HIDE!
4. The shadows are chasing me!

**Walks around.** Nothing is going on. About every half minute, one of them talks. Longer lines are fine here.

1. Shh. That shadow wasn't there before.
2. I counted us. I got one too many.
3. If I whisper, they can't find me... right?
4. Something touched me. Oh. It was my own hand.

**Lines up at a door.** They take their places at a closed door. Quiet.

1. What if the door opens us?
2. Shh... I think the handle blinked.

**Hears something.** They hear a sound behind the door, and then shoot through it.

1. It breathed. THE DOOR BREATHED!
2. Did you hear... THERE IT IS AGAIN!

**Goes in.** The door is open, and they go in.

1. Lights on, lights on, LIGHTS ON!
2. I'm not looking... I'M GOING IN!

**The room is empty.** They are through the door and nobody is there.

1. Nobody... that's even worse...
2. It's empty. Why is it so EMPTY?


## Warden

Trained guards. Calm, short, over the radio. They never shout without a reason.

### Warden 1

The leader. Gives orders in as few words as possible.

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

### Warden 2

Dry and bored. Has done this a hundred times.

**Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.

1. Lovely.
2. Ow. Noted.
3. There goes the vest.
4. (a tired sigh)
5. Every single shift.
6. That'll itch tomorrow.

**Dies.** His last words. Cuts off anything else he says.

1. Finally... a day off...
2. Two weeks... from my pension...
3. Someone... finish my coffee...

**Dazed.** A blow to the head or a flash has knocked him silly.

1. Oh, good. Two of everything.
2. I need a coffee.

**Something breaks.** A joint, his back or his neck breaks, or a part comes off.

1. Well, that's not going back.
2. I was using that.

**Stabbed or cut.** A blade goes in.

1. A knife. How old-fashioned.
2. Mind the uniform.

**Sees an enemy.** He notices a player or another squad and the fight starts.

1. Here we go again.
2. Oh look. Another one.
3. There goes my break.

**While fighting.** Now and then during a fight. One of the squad at a time.

1. Any time you like, lads.
2. I've seen better aim.
3. My coffee's getting cold.
4. Yes, yes, very scary.
5. Can we wrap this up?

**Under fire.** Bullets fly past close by.

1. He's awake, then.
2. Bit rude.
3. I'll just wait here.

**Reloads.** He puts in a new magazine.

1. Out. Give me a moment.
2. Empty. Like my cup.
3. Hold on. New mag.

**Loses his gun.** The gun falls or is knocked out of his hands.

1. Dropped it. Wonderful.
2. There goes the rifle. Again.

**A friend falls.** Somebody in his own squad has just been killed near him.

1. He still had my mug.
2. Well, he's off early.
3. He owed me a night shift.

**Brings somebody down.** He has just put a player on the ground.

1. That's him sorted.
2. Down he goes. Kettle on.

**Comes to help.** Another one of the squad is fighting, and he moves in from the side.

1. Fine. I'll go round the side.
2. Hold on, I'm coming. Slowly.

**Walks around.** Nothing is going on. About every half minute, one of them talks. Longer lines are fine here.

1. Twenty years, and it's always corridors.
2. I had a hot coffee once. Good times.
3. If anyone finds a chair, it's mine.
4. Four hours left. Not that I'm counting.

**Lines up at a door.** They take their places at a closed door. Quiet.

1. Door number nine thousand.
2. Usual places. Try to look awake.

**Goes in.** The door is open, and they go in.

1. In we go. Hooray.
2. After you. No? Fine.

**The room is empty.** They are through the door and nobody is there.

1. Empty. My favorite kind.
2. Nobody. Not even a kettle.

### Warden 3

By the book. Reports everything.

**Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.

1. Injury, minor.
2. Reporting one hit.
3. Correction. Two hits.
4. (a stiff cough)
5. Damage to bun. Logging it.
6. Still fit for duty.

**Dies.** His last words. Cuts off anything else he says.

1. End... of report...
2. Please file... my form...
3. Requesting... permission... to fall...

**Dazed.** A blow to the head or a flash has knocked him silly.

1. Report... unclear. Say again?
2. Which way is north, please?

**Something breaks.** A joint, his back or his neck breaks, or a part comes off.

1. Reporting one part missing.
2. That is not regulation shape.

**Stabbed or cut.** A blade goes in.

1. Stab wound. One. Deep.
2. Knives must be signed in!

**Sees an enemy.** He notices a player or another squad and the fight starts.

1. Reporting one intruder.
2. Contact, no visitor badge.
3. Control, we have company.

**While fighting.** Now and then during a fight. One of the squad at a time.

1. Shots fired. Many.
2. Intruder still not cooperating.
3. Aim, breathe, squeeze. Page four.
4. Control, fight still in progress.
5. Sir, you must sign in!

**Under fire.** Bullets fly past close by.

1. Incoming rounds. Lost count.
2. Near miss. Logging it.
3. Keeping head down, as trained.

**Reloads.** He puts in a new magazine.

1. Magazine empty. Replacing.
2. Thirty used. Thirty more.
3. Reload, step one. Step two.

**Loses his gun.** The gun falls or is knocked out of his hands.

1. Reporting one rifle, missing.
2. I signed for that rifle!

**A friend falls.** Somebody in his own squad has just been killed near him.

1. Control, we are one short.
2. Officer lost. Noting the time.
3. His badge number was seven.

**Brings somebody down.** He has just put a player on the ground.

1. Intruder on the floor. Logged.
2. Control, one arrest. Sort of.

**Comes to help.** Another one of the squad is fighting, and he moves in from the side.

1. Leaving my post to assist.
2. Backup coming from the side, as planned.

**Walks around.** Nothing is going on. About every half minute, one of them talks. Longer lines are fine here.

1. Control, nothing to report. I repeat, nothing.
2. That light is out. I'm writing that down.
3. Patrol is two minutes late. I'll need a reason.
4. Reminder: buns must be buttoned on duty.

**Lines up at a door.** They take their places at a closed door. Quiet.

1. Door closed. Team in position.
2. Checklist. Door, yes. Team, yes.

**Goes in.** The door is open, and they go in.

1. Control, we are going in.
2. Entry, by the numbers. One, two.

**The room is empty.** They are through the door and nobody is there.

1. Zero persons found. Room checked.
2. All corners checked. All four.


## Breaker

They kick the door in and enjoy it. Loud, rough, in gas masks.

### Breaker 1

The loud one. Every sentence is a battle cry.

**Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.

1. PAIN IS BREAKFAST!
2. HIT ME LIKE YOU MEAN IT!
3. (a war cry, cut short)
4. I'VE HAD WORSE FROM DOORS!
5. MY MUSTARD IS WAR PAINT!
6. RAAAH! NOT ENOUGH!

**Dies.** His last words. Cuts off anything else he says.

1. TELL THE DOORS... I WON!
2. I DIE... LOUD!
3. ONE... LAST... CHARGE...

**Dazed.** A blow to the head or a flash has knocked him silly.

1. WHO RANG THAT BELL?
2. I'LL FIGHT ALL THREE OF YOU!

**Something breaks.** A joint, his back or his neck breaks, or a part comes off.

1. I'LL HIT YOU WITH THE LOOSE BIT!
2. BREAK THE REST! I DARE YOU!

**Stabbed or cut.** A blade goes in.

1. YOU CALL THAT A KNIFE WOUND?
2. I'LL KEEP THE BLADE! THANK YOU!

**Sees an enemy.** He notices a player or another squad and the fight starts.

1. ENEMY! GLORIOUS ENEMY!
2. CHAAARGE!
3. YOU! YES, YOU!

**While fighting.** Now and then during a fight. One of the squad at a time.

1. FOR THE BUN!
2. TASTE MY BOOT!
3. FORWARD! ALWAYS FORWARD!
4. I EAT WALLS LIKE YOU!
5. NO GRILL CAN HOLD ME!

**Under fire.** Bullets fly past close by.

1. BULLETS FEAR ME!
2. SHOOT STRAIGHT, COWARD!
3. I LOVE THAT SOUND!

**Reloads.** He puts in a new magazine.

1. EMPTY! FEED THE BEAST!
2. MORE BULLETS! MORE GLORY!
3. THE GUN IS HUNGRY!

**Loses his gun.** The gun falls or is knocked out of his hands.

1. THEN I'LL USE MY BOOT!
2. GO, GUN! FIGHT WITHOUT ME!

**A friend falls.** Somebody in his own squad has just been killed near him.

1. SING FOR OUR BROTHER!
2. I'LL BREAK TEN DOORS FOR HIM!
3. HIS BOOTS WILL MARCH AGAIN!

**Brings somebody down.** He has just put a player on the ground.

1. VICTORY! VICTORY!
2. FLATTER THAN A DOOR!

**Comes to help.** Another one of the squad is fighting, and he moves in from the side.

1. HOLD ON, BROTHER! I BRING BOOTS!
2. ROUND THE SIDE! FOR GLORY!

**Walks around.** Nothing is going on. About every half minute, one of them talks. Longer lines are fine here.

1. I SMELL A DOOR! A BIG ONE!
2. MY LEFT BOOT IS CALLED THUNDER!
3. I AM WHISPERING! THIS IS WHISPERING!
4. WHO WANTS TO MARCH LOUDER?

**Lines up at a door.** They take their places at a closed door. Quiet.

1. Thunder is ready! Is the door ready?
2. Say goodbye to your hinges!

**Goes in.** The door is open, and they go in.

1. THUNDER SAYS HELLO!
2. DOWN GOES THE DOOR! IN! IN!

**The room is empty.** They are through the door and nobody is there.

1. THE ROOM SURRENDERED!
2. COWARDS! THEY HEARD MY BOOTS!

### Breaker 2

Laughs at everything, also when he is hit.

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

### Breaker 3

Deep and slow. Says little, means all of it.

**Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.

1. No.
2. Mosquito.
3. (one deep, low hum)
4. Mother hits harder.
5. I felt that. Barely.
6. Your turn is ending.

**Dies.** His last words. Cuts off anything else he says.

1. Good... fight.
2. Now... I rest.
3. Mother... I am coming home.

**Dazed.** A blow to the head or a flash has knocked him silly.

1. Hm. The floor is moving.
2. Wait. I am... thinking.

**Something breaks.** A joint, his back or his neck breaks, or a part comes off.

1. I did not need it.
2. Hm. That was attached.

**Stabbed or cut.** A blade goes in.

1. Small knife.
2. You will want that back.

**Sees an enemy.** He notices a player or another squad and the fight starts.

1. You.
2. There you are.
3. Bad day for you.

**While fighting.** Now and then during a fight. One of the squad at a time.

1. I am not in a hurry.
2. Stand still.
3. You are small.
4. Walls do not help.
5. I keep coming.

**Under fire.** Bullets fly past close by.

1. Noisy flies.
2. Rain.
3. You waste metal.

**Reloads.** He puts in a new magazine.

1. Empty. Not for long.
2. One moment. Then you.
3. Empty again. Patience.

**Loses his gun.** The gun falls or is knocked out of his hands.

1. I have hands.
2. Guns come. Guns go.

**A friend falls.** Somebody in his own squad has just been killed near him.

1. He was my friend.
2. I will remember this.
3. Sleep, little brother.

**Brings somebody down.** He has just put a player on the ground.

1. Told you.
2. Lie there. Think.

**Comes to help.** Another one of the squad is fighting, and he moves in from the side.

1. Brother. I am here.
2. I walk. You hold.

**Walks around.** Nothing is going on. About every half minute, one of them talks. Longer lines are fine here.

1. Mother makes good soup.
2. Silence is nice. Keep it.
3. I once met a strong door. I respect it still.
4. I water my plant on Sundays. Its name is Little Tree.

**Lines up at a door.** They take their places at a closed door. Quiet.

1. Sorry, door.
2. It is only wood.

**Goes in.** The door is open, and they go in.

1. We are inside now.
2. Nobody leaves.

**The room is empty.** They are through the door and nobody is there.

1. Empty. Poor door.
2. No one. I will wait.


## Magpie

Two thieves. They are here for the loot and argue about it.

### Magpie 1

The greedy one. Already counting the money.

**Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.

1. That's coming out of your pocket!
2. Do you know what I'm worth?
3. (a gasp, like seeing a big bill)
4. You'll get a bill for that!
5. Not the gold tooth!
6. Ow! Ten coins for that!

**Dies.** His last words. Cuts off anything else he says.

1. Bury me... with the money...
2. My boat... I never bought... my boat...
3. Did we... at least... make a profit?

**Dazed.** A blow to the head or a flash has knocked him silly.

1. Forty, sixty... a hundred and banana...
2. Who's holding my wallet?

**Something breaks.** A joint, his back or his neck breaks, or a part comes off.

1. That was my counting side!
2. I'll sell you that piece!

**Stabbed or cut.** A blade goes in.

1. Nice knife! How much?
2. It's in me, so it's mine!

**Sees an enemy.** He notices a player or another squad and the fight starts.

1. Ooh! A walking wallet!
2. Customer! Customer!
3. Those boots are worth a fortune!

**While fighting.** Now and then during a fight. One of the squad at a time.

1. Not the helmet, I can sell that!
2. Your money AND your life!
3. Think of the boat!
4. Every bullet costs me money!
5. Hand over the watch!

**Under fire.** Bullets fly past close by.

1. Careful! That wall's worth money!
2. You can't afford to hit me!
3. Keep shooting, I'll sell the shells!

**Reloads.** He puts in a new magazine.

1. Empty! There goes my profit!
2. Another mag? They cost a fortune!
3. Empty gun, empty wallet!

**Loses his gun.** The gun falls or is knocked out of his hands.

1. I hadn't finished paying for that!
2. Finder's fee! Finder's fee!

**A friend falls.** Somebody in his own squad has just been killed near him.

1. I'll look after his share!
2. He owed me twenty!
3. A hundred percent for me? Oh. Oh no.

**Brings somebody down.** He has just put a player on the ground.

1. Ka-ching!
2. Everything he's got is half price!

**Runs away.** He gets frightened and runs.

1. Save the money! Then me!
2. I can't spend it if I'm dead!
3. Sale's over! Shop's closed!
4. Not my pockets! They're full!

**Walks around.** Nothing is going on. About every half minute, one of them talks. Longer lines are fine here.

1. Two more rooms and I can buy the boat.
2. I counted the money again. It's still not enough.
3. How much for that lamp, do you think?
4. You carry it, I'll own it. That's teamwork.

**Lines up at a door.** They take their places at a closed door. Quiet.

1. I can smell gold behind this one.
2. Locked doors mean good stuff. Get ready.

**Hears something.** They hear a sound behind the door, and then shoot through it.

1. Something's rattling! It'd better be coins!
2. Hands off my treasure, whoever you are!

**Goes in.** The door is open, and they go in.

1. Mine! Mine! All mine!
2. Open for business!

**The room is empty.** They are through the door and nobody is there.

1. No people. Just prices.
2. All ours! Well, all mine.

### Magpie 2

The nervous one. Wants to go home with what they have.

**Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.

1. I knew this would happen!
2. (a shaky whine)
3. I said let's go home!
4. Ow! Take the bag, take it!
5. Oh, that's bad, that's bad!
6. I bruise easily!

**Dies.** His last words. Cuts off anything else he says.

1. I left... the soup on...
2. We had... enough...
3. Told you... one room... too many...

**Dazed.** A blow to the head or a flash has knocked him silly.

1. Are we home yet?
2. Mittens? Is that you, kitty?

**Something breaks.** A joint, his back or his neck breaks, or a part comes off.

1. I can't go home like this!
2. Oh no, oh no, that's off!

**Stabbed or cut.** A blade goes in.

1. You can have it all, just stop poking!
2. I faint when I see mustard!

**Sees an enemy.** He notices a player or another squad and the fight starts.

1. I told you someone lived here!
2. Oh no. He saw us!
3. We were just leaving!

**While fighting.** Now and then during a fight. One of the squad at a time.

1. Can we give it back?
2. Is it too late to say sorry?
3. We've got enough! We've got enough!
4. Who's going to feed my cat?
5. Please just let us leave!

**Under fire.** Bullets fly past close by.

1. I'm too nervous for this!
2. That one had my name on it!
3. Home, home, I want my sofa!

**Reloads.** He puts in a new magazine.

1. I'm out! Oh, why am I out?
2. Don't rush me, I'll drop it!
3. Empty! Is that a sign? It's a sign!

**Loses his gun.** The gun falls or is knocked out of his hands.

1. Good! I never liked it!
2. I'm not holding anything! See? See?

**A friend falls.** Somebody in his own squad has just been killed near him.

1. No, no, you had the van keys!
2. I can't do this on my own!
3. One more room, he said!

**Brings somebody down.** He has just put a player on the ground.

1. Oh no, is he all right?
2. Quick, let's leave before he's up!

**Runs away.** He gets frightened and runs.

1. I'm going home! Right now!
2. Keep the bag! Keep the bag!
3. Mittens, I'm coming!
4. I've got a cat! I've got a cat!

**Walks around.** Nothing is going on. About every half minute, one of them talks. Longer lines are fine here.

1. We've got a lamp and two spoons. Let's call it a night.
2. Did I leave the stove on? I left the stove on.
3. My cat gets worried if I'm late.
4. What if the owner comes back?

**Lines up at a door.** They take their places at a closed door. Quiet.

1. We could just... not open it.
2. Last one, all right? You promised.

**Hears something.** They hear a sound behind the door, and then shoot through it.

1. The owner's home! Shoot! No, sorry! Shoot!
2. That was a footstep! I know footsteps!

**Goes in.** The door is open, and they go in.

1. Quick look, then home!
2. Sorry! Sorry to bother you!

**The room is empty.** They are through the door and nobody is there.

1. Nobody. Good. Can we go now?
2. Oh, thank goodness. It's empty.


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


## Berserker

The Stalker's big friend. Heavy armor, brass knuckles, no gun. Runs at people and punches them across the room.

**Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.

1. (a deep grunt)
2. Harder!
3. That all you got?
4. (a growl)
5. Good! Again!
6. I felt that. Almost.

**Dies.** His last words. Cuts off anything else he says.

1. Finally... a good one...
2. Boss... I'm tired...
3. (a roar that runs out of air)

**Dazed.** A blow to the head or a flash has knocked him silly.

1. (shakes his head and growls)
2. Who rang the bell?

**Something breaks.** A joint, his back or his neck breaks, or a part comes off.

1. I've got another one!
2. (a furious scream)

**Stabbed or cut.** A blade goes in.

1. Knives are for sandwiches!
2. (an angry roar)

**Sees an enemy.** He notices a player or another squad and the fight starts.

1. You! Come here!
2. There you are, little one!
3. Mine! That one's mine!

**While fighting.** Now and then during a fight. One of the squad at a time.

1. Left! Right! Left!
2. Stay still!
3. Eat brass!
4. (punching noises: hah! hah! hah!)
5. Fly, little sausage!

**A friend falls.** Somebody in his own squad has just been killed near him.

1. No! NO! You're dead!
2. (a long scream of rage)
3. Now I'm angry!

**Brings somebody down.** He has just put a player on the ground.

1. Sit down!
2. One punch! Who's next?

**Charges.** He runs straight at somebody with his fists up. This is the warning to get out of his way.

1. (a battle roar)
2. Here I come!
3. Don't you run!
4. Coming through!
5. Hug time!

**Catches his breath.** He missed, ran into a wall or was hit in the legs. Now is the time to shoot him.

1. (heavy panting)
2. Wait... wait there...
3. These boots... are heavy...
4. My legs! Not the legs!


## Sniper

The Stalker's other friend. Stays far away with a rifle and a red laser, and leaves when somebody gets close.

**Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.

1. (a sharp breath)
2. I'm hit.
3. Ah. Rude.
4. (a groan through the teeth)
5. Good shot.
6. They found my range.

**Dies.** His last words. Cuts off anything else he says.

1. Never... saw it... coming...
2. Nice... shot...
3. (a slow last breath)

**Dazed.** A blow to the head or a flash has knocked him silly.

1. Everything's out of focus.
2. Two targets. No... one.

**Something breaks.** A joint, his back or his neck breaks, or a part comes off.

1. My trigger hand!
2. (a held-back scream)

**Stabbed or cut.** A blade goes in.

1. How did you get this close?
2. (a shocked gasp)

**Sees an enemy.** He notices a player or another squad and the fight starts.

1. There you are.
2. Movement. Far side.
3. I have eyes on somebody.

**While fighting.** Now and then during a fight. One of the squad at a time.

1. Wind is nothing.
2. Next one won't miss.
3. Stay where you are, please.
4. Keep running. It helps.
5. One shot at a time.

**Reloads.** He puts in a new magazine.

1. Fresh magazine.
2. Counting again from one.
3. A moment, please.

**Loses his gun.** The gun falls or is knocked out of his hands.

1. My rifle!
2. No, no. Not her.

**A friend falls.** Somebody in his own squad has just been killed near him.

1. They got him. My turn.
2. I saw who did that.
3. Then I'll finish it alone.

**Brings somebody down.** He has just put a player on the ground.

1. Goodnight.
2. Right on the red dot.

**Aims.** His red laser is on somebody, and he shoots a second later. Quiet and slow.

1. Hold still.
2. (a slow breath out)
3. Say cheese.
4. Just a little to the left...
5. Got you.

**Somebody gets close.** A player is right beside him. He stops aiming and leaves.

1. Too close! Too close!
2. Personal space, please!
3. I don't do close!
4. Boss! He's up here!


## The guide

The friendly one in the Hub who shows new players how to revive their friends. Talks to one person, right in front of him.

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

**Nobody helped.** Nobody hit him for twenty seconds, so he gets up by himself.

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

**Custom clothes.** They ask how to get custom clothes. He turns around and points at the menu beside the mirror.

1. Over there, to the right of the mirror.

**Says goodbye.** They pick "Goodbye". He waves.

1. See you!
2. Take care out there!
3. God bless!
