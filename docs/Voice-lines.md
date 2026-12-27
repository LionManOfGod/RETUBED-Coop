# Voice lines

Made by `tools/voices/make.py` from `tools/voices/lines.json`. Change that file, not this one.

Every moment can have up to **20 recordings** for each character. One is enough. The game picks one at random and never the same one twice in a row. A moment without a recording keeps the game's own voice, so nobody has to do all of them. There is no script: make up your own words, or only make a sound.

| Character | Good number of recordings | The most important ones |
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
| Berserker | 42 | 34 |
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
| **Torpedo 1: charging up** (`torpedo-charge`) | A friend of his died or he lost a lot of health. He stops for one second and gathers all his strength, right before he flies at somebody. | 3 | Berserker |
| **Torpedo 2: the flight** (`torpedo`) | He flies through the air head first, across the whole map, right at somebody. It starts when he takes off and stops the moment he hits. | 2 | Berserker |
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

- **Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.
- **Dies.** His last words. Cuts off anything else he says.
- **Dazed.** A blow to the head or a flash has knocked him silly.
- **Something breaks.** A joint, his back or his neck breaks, or a part comes off.
- **Stabbed or cut.** A blade goes in.
- **Sees an enemy.** He notices a player or another squad and the fight starts.
- **While fighting.** Now and then during a fight. One of the squad at a time.
- **Under fire.** Bullets fly past close by.
- **Reloads.** He puts in a new magazine.
- **Loses his gun.** The gun falls or is knocked out of his hands.
- **A friend falls.** Somebody in his own squad has just been killed near him.
- **Brings somebody down.** He has just put a player on the ground.
- **Runs away.** He gets frightened and runs.
- **Walks around.** Nothing is going on. About every half minute, one of them talks. Longer lines are fine here.
- **Lines up at a door.** They take their places at a closed door. Quiet.
- **Hears something.** They hear a sound behind the door, and then shoot through it.
- **Goes in.** The door is open, and they go in.
- **The room is empty.** They are through the door and nobody is there.

### Timmy 2

Cheerful and hopeful. Sure that it will go well this time.

- **Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.
- **Dies.** His last words. Cuts off anything else he says.
- **Dazed.** A blow to the head or a flash has knocked him silly.
- **Something breaks.** A joint, his back or his neck breaks, or a part comes off.
- **Stabbed or cut.** A blade goes in.
- **Sees an enemy.** He notices a player or another squad and the fight starts.
- **While fighting.** Now and then during a fight. One of the squad at a time.
- **Under fire.** Bullets fly past close by.
- **Reloads.** He puts in a new magazine.
- **Loses his gun.** The gun falls or is knocked out of his hands.
- **A friend falls.** Somebody in his own squad has just been killed near him.
- **Brings somebody down.** He has just put a player on the ground.
- **Runs away.** He gets frightened and runs.
- **Walks around.** Nothing is going on. About every half minute, one of them talks. Longer lines are fine here.
- **Lines up at a door.** They take their places at a closed door. Quiet.
- **Hears something.** They hear a sound behind the door, and then shoot through it.
- **Goes in.** The door is open, and they go in.
- **The room is empty.** They are through the door and nobody is there.

### Timmy 3

Complains about everything: his feet, the smell, the pay.

- **Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.
- **Dies.** His last words. Cuts off anything else he says.
- **Dazed.** A blow to the head or a flash has knocked him silly.
- **Something breaks.** A joint, his back or his neck breaks, or a part comes off.
- **Stabbed or cut.** A blade goes in.
- **Sees an enemy.** He notices a player or another squad and the fight starts.
- **While fighting.** Now and then during a fight. One of the squad at a time.
- **Under fire.** Bullets fly past close by.
- **Reloads.** He puts in a new magazine.
- **Loses his gun.** The gun falls or is knocked out of his hands.
- **A friend falls.** Somebody in his own squad has just been killed near him.
- **Brings somebody down.** He has just put a player on the ground.
- **Runs away.** He gets frightened and runs.
- **Walks around.** Nothing is going on. About every half minute, one of them talks. Longer lines are fine here.
- **Lines up at a door.** They take their places at a closed door. Quiet.
- **Hears something.** They hear a sound behind the door, and then shoot through it.
- **Goes in.** The door is open, and they go in.
- **The room is empty.** They are through the door and nobody is there.

### Timmy 4

Quiet and jumpy. Whispers, then suddenly screams.

- **Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.
- **Dies.** His last words. Cuts off anything else he says.
- **Dazed.** A blow to the head or a flash has knocked him silly.
- **Something breaks.** A joint, his back or his neck breaks, or a part comes off.
- **Stabbed or cut.** A blade goes in.
- **Sees an enemy.** He notices a player or another squad and the fight starts.
- **While fighting.** Now and then during a fight. One of the squad at a time.
- **Under fire.** Bullets fly past close by.
- **Reloads.** He puts in a new magazine.
- **Loses his gun.** The gun falls or is knocked out of his hands.
- **A friend falls.** Somebody in his own squad has just been killed near him.
- **Brings somebody down.** He has just put a player on the ground.
- **Runs away.** He gets frightened and runs.
- **Walks around.** Nothing is going on. About every half minute, one of them talks. Longer lines are fine here.
- **Lines up at a door.** They take their places at a closed door. Quiet.
- **Hears something.** They hear a sound behind the door, and then shoot through it.
- **Goes in.** The door is open, and they go in.
- **The room is empty.** They are through the door and nobody is there.


## Warden

Trained guards. Calm, short, over the radio. They never shout without a reason.

### Warden 1

The leader. Gives orders in as few words as possible.

- **Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.
- **Dies.** His last words. Cuts off anything else he says.
- **Dazed.** A blow to the head or a flash has knocked him silly.
- **Something breaks.** A joint, his back or his neck breaks, or a part comes off.
- **Stabbed or cut.** A blade goes in.
- **Sees an enemy.** He notices a player or another squad and the fight starts.
- **While fighting.** Now and then during a fight. One of the squad at a time.
- **Under fire.** Bullets fly past close by.
- **Reloads.** He puts in a new magazine.
- **Loses his gun.** The gun falls or is knocked out of his hands.
- **A friend falls.** Somebody in his own squad has just been killed near him.
- **Brings somebody down.** He has just put a player on the ground.
- **Comes to help.** Another one of the squad is fighting, and he moves in from the side.
- **Walks around.** Nothing is going on. About every half minute, one of them talks. Longer lines are fine here.
- **Lines up at a door.** They take their places at a closed door. Quiet.
- **Goes in.** The door is open, and they go in.
- **The room is empty.** They are through the door and nobody is there.

### Warden 2

Dry and bored. Has done this a hundred times.

- **Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.
- **Dies.** His last words. Cuts off anything else he says.
- **Dazed.** A blow to the head or a flash has knocked him silly.
- **Something breaks.** A joint, his back or his neck breaks, or a part comes off.
- **Stabbed or cut.** A blade goes in.
- **Sees an enemy.** He notices a player or another squad and the fight starts.
- **While fighting.** Now and then during a fight. One of the squad at a time.
- **Under fire.** Bullets fly past close by.
- **Reloads.** He puts in a new magazine.
- **Loses his gun.** The gun falls or is knocked out of his hands.
- **A friend falls.** Somebody in his own squad has just been killed near him.
- **Brings somebody down.** He has just put a player on the ground.
- **Comes to help.** Another one of the squad is fighting, and he moves in from the side.
- **Walks around.** Nothing is going on. About every half minute, one of them talks. Longer lines are fine here.
- **Lines up at a door.** They take their places at a closed door. Quiet.
- **Goes in.** The door is open, and they go in.
- **The room is empty.** They are through the door and nobody is there.

### Warden 3

By the book. Reports everything.

- **Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.
- **Dies.** His last words. Cuts off anything else he says.
- **Dazed.** A blow to the head or a flash has knocked him silly.
- **Something breaks.** A joint, his back or his neck breaks, or a part comes off.
- **Stabbed or cut.** A blade goes in.
- **Sees an enemy.** He notices a player or another squad and the fight starts.
- **While fighting.** Now and then during a fight. One of the squad at a time.
- **Under fire.** Bullets fly past close by.
- **Reloads.** He puts in a new magazine.
- **Loses his gun.** The gun falls or is knocked out of his hands.
- **A friend falls.** Somebody in his own squad has just been killed near him.
- **Brings somebody down.** He has just put a player on the ground.
- **Comes to help.** Another one of the squad is fighting, and he moves in from the side.
- **Walks around.** Nothing is going on. About every half minute, one of them talks. Longer lines are fine here.
- **Lines up at a door.** They take their places at a closed door. Quiet.
- **Goes in.** The door is open, and they go in.
- **The room is empty.** They are through the door and nobody is there.


## Breaker

They kick the door in and enjoy it. Loud, rough, in gas masks.

### Breaker 1

The loud one. Every sentence is a battle cry.

- **Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.
- **Dies.** His last words. Cuts off anything else he says.
- **Dazed.** A blow to the head or a flash has knocked him silly.
- **Something breaks.** A joint, his back or his neck breaks, or a part comes off.
- **Stabbed or cut.** A blade goes in.
- **Sees an enemy.** He notices a player or another squad and the fight starts.
- **While fighting.** Now and then during a fight. One of the squad at a time.
- **Under fire.** Bullets fly past close by.
- **Reloads.** He puts in a new magazine.
- **Loses his gun.** The gun falls or is knocked out of his hands.
- **A friend falls.** Somebody in his own squad has just been killed near him.
- **Brings somebody down.** He has just put a player on the ground.
- **Comes to help.** Another one of the squad is fighting, and he moves in from the side.
- **Walks around.** Nothing is going on. About every half minute, one of them talks. Longer lines are fine here.
- **Lines up at a door.** They take their places at a closed door. Quiet.
- **Goes in.** The door is open, and they go in.
- **The room is empty.** They are through the door and nobody is there.

### Breaker 2

Laughs at everything, also when he is hit.

- **Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.
- **Dies.** His last words. Cuts off anything else he says.
- **Dazed.** A blow to the head or a flash has knocked him silly.
- **Something breaks.** A joint, his back or his neck breaks, or a part comes off.
- **Stabbed or cut.** A blade goes in.
- **Sees an enemy.** He notices a player or another squad and the fight starts.
- **While fighting.** Now and then during a fight. One of the squad at a time.
- **Under fire.** Bullets fly past close by.
- **Reloads.** He puts in a new magazine.
- **Loses his gun.** The gun falls or is knocked out of his hands.
- **A friend falls.** Somebody in his own squad has just been killed near him.
- **Brings somebody down.** He has just put a player on the ground.
- **Comes to help.** Another one of the squad is fighting, and he moves in from the side.
- **Walks around.** Nothing is going on. About every half minute, one of them talks. Longer lines are fine here.
- **Lines up at a door.** They take their places at a closed door. Quiet.
- **Goes in.** The door is open, and they go in.
- **The room is empty.** They are through the door and nobody is there.

### Breaker 3

Deep and slow. Says little, means all of it.

- **Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.
- **Dies.** His last words. Cuts off anything else he says.
- **Dazed.** A blow to the head or a flash has knocked him silly.
- **Something breaks.** A joint, his back or his neck breaks, or a part comes off.
- **Stabbed or cut.** A blade goes in.
- **Sees an enemy.** He notices a player or another squad and the fight starts.
- **While fighting.** Now and then during a fight. One of the squad at a time.
- **Under fire.** Bullets fly past close by.
- **Reloads.** He puts in a new magazine.
- **Loses his gun.** The gun falls or is knocked out of his hands.
- **A friend falls.** Somebody in his own squad has just been killed near him.
- **Brings somebody down.** He has just put a player on the ground.
- **Comes to help.** Another one of the squad is fighting, and he moves in from the side.
- **Walks around.** Nothing is going on. About every half minute, one of them talks. Longer lines are fine here.
- **Lines up at a door.** They take their places at a closed door. Quiet.
- **Goes in.** The door is open, and they go in.
- **The room is empty.** They are through the door and nobody is there.


## Magpie

Two thieves. They are here for the loot and argue about it.

### Magpie 1

The greedy one. Already counting the money.

- **Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.
- **Dies.** His last words. Cuts off anything else he says.
- **Dazed.** A blow to the head or a flash has knocked him silly.
- **Something breaks.** A joint, his back or his neck breaks, or a part comes off.
- **Stabbed or cut.** A blade goes in.
- **Sees an enemy.** He notices a player or another squad and the fight starts.
- **While fighting.** Now and then during a fight. One of the squad at a time.
- **Under fire.** Bullets fly past close by.
- **Reloads.** He puts in a new magazine.
- **Loses his gun.** The gun falls or is knocked out of his hands.
- **A friend falls.** Somebody in his own squad has just been killed near him.
- **Brings somebody down.** He has just put a player on the ground.
- **Runs away.** He gets frightened and runs.
- **Walks around.** Nothing is going on. About every half minute, one of them talks. Longer lines are fine here.
- **Lines up at a door.** They take their places at a closed door. Quiet.
- **Hears something.** They hear a sound behind the door, and then shoot through it.
- **Goes in.** The door is open, and they go in.
- **The room is empty.** They are through the door and nobody is there.

### Magpie 2

The nervous one. Wants to go home with what they have.

- **Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.
- **Dies.** His last words. Cuts off anything else he says.
- **Dazed.** A blow to the head or a flash has knocked him silly.
- **Something breaks.** A joint, his back or his neck breaks, or a part comes off.
- **Stabbed or cut.** A blade goes in.
- **Sees an enemy.** He notices a player or another squad and the fight starts.
- **While fighting.** Now and then during a fight. One of the squad at a time.
- **Under fire.** Bullets fly past close by.
- **Reloads.** He puts in a new magazine.
- **Loses his gun.** The gun falls or is knocked out of his hands.
- **A friend falls.** Somebody in his own squad has just been killed near him.
- **Brings somebody down.** He has just put a player on the ground.
- **Runs away.** He gets frightened and runs.
- **Walks around.** Nothing is going on. About every half minute, one of them talks. Longer lines are fine here.
- **Lines up at a door.** They take their places at a closed door. Quiet.
- **Hears something.** They hear a sound behind the door, and then shoot through it.
- **Goes in.** The door is open, and they go in.
- **The room is empty.** They are through the door and nobody is there.


## Stalker

Alone. Follows people, strikes from behind and runs when he is seen. Mostly whispers.

- **Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help.
- **Dies.** His last words. Cuts off anything else he says.
- **Dazed.** A blow to the head or a flash has knocked him silly.
- **Something breaks.** A joint, his back or his neck breaks, or a part comes off.
- **Stabbed or cut.** A blade goes in.
- **Loses his gun.** The gun falls or is knocked out of his hands.
- **Brings somebody down.** He has just put a player on the ground.
- **Follows somebody.** He is close, and the player does not know. Whisper. This is the only warning they get.
- **Strikes.** He comes out and starts to shoot.
- **Is seen.** Somebody looks right at him, and he runs.


## Berserker

The Stalker's big friend. Heavy armor, brass knuckles, no gun. Runs at people and punches them across the room.

- **Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help. *He barely cares, or he even likes it. Grunts, growls, laughs, dares you to hit harder.*
- **Dies.** His last words. Cuts off anything else he says. *A giant finally runs out of strength. Respect for whoever beat him, or one last roar.*
- **Dazed.** A blow to the head or a flash has knocked him silly. *Groggy and confused, like after walking into a door. It lasts two seconds, so keep it short.*
- **Something breaks.** A joint, his back or his neck breaks, or a part comes off. *Rage, not fear. He goes on anyway.*
- **Stabbed or cut.** A blade goes in. *Annoyed that somebody brought a knife to a fist fight.*
- **Sees an enemy.** He notices a player or another squad and the fight starts. *Pure joy. He found somebody to punch.*
- **While fighting.** Now and then during a fight. One of the squad at a time. *He is punching right now. Out of breath, one shout for each blow.*
- **A friend falls.** Somebody in his own squad has just been killed near him. *The Stalker or the Sniper is dead. He loses his temper, and from now on he rests less.*
- **Brings somebody down.** He has just put a player on the ground. *Proud. Next one, please.*
- **Charges.** He runs straight at somebody with his fists up. This is the warning to get out of his way. *A loud battle cry from down the hall. Scary, but he is having fun.*
- **Torpedo 1: charging up.** A friend of his died or he lost a lot of health. He stops for one second and gathers all his strength, right before he flies at somebody. **Length: About 1 second. It is cut off when he takes off.** *Something heavy that winds up: a sharp breath in, or a growl that gets louder and is about to burst.*
- **Torpedo 2: the flight.** He flies through the air head first, across the whole map, right at somebody. It starts when he takes off and stops the moment he hits. **Length: Over 20 seconds, up to 28. Short flights only play the beginning.** *One endless scream at full power from the very first moment. When you run out of air, breathe in fast and go on. He has lost it completely.*
- **Catches his breath.** He missed, ran into a wall or was hit in the legs. Now is the time to shoot him. *Heavy breathing. He wants you to wait a moment.*


## Sniper

The Stalker's other friend. Stays far away with a rifle and a red laser, and leaves when somebody gets close.

- **Gets hit.** A bullet or a blow hits him. Plays more than anything else, so more takes help. *Surprised and a little offended. He is not used to anybody reaching him. Short and held back.*
- **Dies.** His last words. Cuts off anything else he says. *Quiet disbelief. He never saw it coming.*
- **Dazed.** A blow to the head or a flash has knocked him silly. *Everything is blurry, and he cannot find his target any more.*
- **Something breaks.** A joint, his back or his neck breaks, or a part comes off. *His hands and eyes are his job. He tries to stay calm and fails.*
- **Stabbed or cut.** A blade goes in. *Shocked. How did somebody get this close?*
- **Sees an enemy.** He notices a player or another squad and the fight starts. *Cool and satisfied, almost to himself.*
- **While fighting.** Now and then during a fight. One of the squad at a time. *Between two shots. Patient, polite, a little smug.*
- **Reloads.** He puts in a new magazine. *Unhurried, as if he had all day.*
- **Loses his gun.** The gun falls or is knocked out of his hands. *The one thing he loves just fell on the floor.*
- **A friend falls.** Somebody in his own squad has just been killed near him. *The Stalker or the Berserker is dead. Cold. Now it is personal.*
- **Brings somebody down.** He has just put a player on the ground. *A quiet compliment to himself.*
- **Aims.** His red laser is on somebody, and he shoots a second later. Quiet and slow. *Very calm and quiet, as if he was taking your picture.*
- **Somebody gets close.** A player is right beside him. He stops aiming and leaves. *His calm is gone. Panic and embarrassment while he runs.*


## The guide

The friendly one in the Hub who shows new players how to revive their friends. Talks to one person, right in front of him.

- **Says hello.** Somebody waves at him, and the choices open. He waves back.
- **Starts the lesson.** They ask how to revive a friend. Right after this he punches himself in the head and falls over.
- **Asks to be hit.** He lies on the ground and says one of these every few seconds until he is up again.
- **Nearly awake.** More than half of the stars are gone. Once per lesson.
- **Is awake again.** He gets up. The lesson worked.
- **Nobody helped.** Nobody hit him for twenty seconds, so he gets up by himself.
- **Is shot in the lesson.** Somebody shoots him while he lies there.
- **Is cut in the lesson.** Somebody uses a blade on him while he lies there.
- **Is hit for no reason.** Somebody hits, shoots or cuts him while he just stands there.
- **God.** They pick "God". He puts a hand on his heart.
- **Offers his shirt.** They like his shirt. He has just pulled it off and holds it out to them.
- **What shirt?.** They say "Nice shirt", but he is not wearing one any more.
- **Custom clothes.** They ask how to get custom clothes. He turns around and points at the menu beside the mirror.
- **Says goodbye.** They pick "Goodbye". He waves.
