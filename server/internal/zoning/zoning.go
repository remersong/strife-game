// Package zoning divides land into zones of about equal size whose borders
// follow big streets, rail lines, water and park edges.
//
// Every such line cuts the map into small faces. Faces are first merged into
// zones, then traded between neighboring zones while that improves the result.
package zoning

import (
	"math"
	"math/rand"
	"sort"
)

// Point is a position in meters.
type Point struct{ X, Y float64 }

// Face is a piece of land with no line crossing it. Rings are closed, the
// outer one first.
type Face struct {
	Rings [][]Point
	Size  float64 // square meters, with land nobody can use counted for less
}

// Segment is a straight piece of a line, in either direction.
type Segment [2]Point

func key(a, b Point) Segment {
	if b.X < a.X || b.X == a.X && b.Y < a.Y {
		a, b = b, a
	}
	return Segment{a, b}
}

// Costs gives the cost per meter of a border along each segment: low for
// lines people already see as edges, high for back streets.
type Costs map[Segment]float64

func (c Costs) Set(a, b Point, cost float64) {
	k := key(a, b)
	if old, ok := c[k]; !ok || cost < old {
		c[k] = cost
	}
}

const unknownCost = 2.0

// SizeWeight is how much equal sizes matter against good borders.
var SizeWeight = 9.0

type link struct {
	to   int
	cost float64
}

type divider struct {
	faces  []Face
	links  [][]link
	zone   []int
	size   []float64
	count  []int
	target float64
	scale  float64
}

// Divide returns the zone number of each face, from 0. The result depends only
// on its arguments.
func Divide(faces []Face, costs Costs, target float64, moves int) []int {
	d := &divider{faces: faces, target: target, scale: math.Sqrt(target), links: make([][]link, len(faces)), zone: make([]int, len(faces))}
	d.connect(costs)
	d.merge()
	d.improve(moves)
	return d.numbered()
}

func (d *divider) connect(costs Costs) {
	owner := map[Segment][]int{}
	var order []Segment
	for i, f := range d.faces {
		for _, r := range f.Rings {
			for j := 1; j < len(r); j++ {
				k := key(r[j-1], r[j])
				if owner[k] == nil {
					order = append(order, k)
				}
				owner[k] = append(owner[k], i)
			}
		}
	}
	shared := make([]map[int]float64, len(d.faces))
	for i := range shared {
		shared[i] = map[int]float64{}
	}
	for _, k := range order {
		o := owner[k]
		if len(o) == 1 {
			continue
		}
		c, ok := costs[k]
		if !ok {
			c = unknownCost
		}
		c *= math.Hypot(k[0].X-k[1].X, k[0].Y-k[1].Y)
		shared[o[0]][o[1]] += c
		shared[o[1]][o[0]] += c
	}
	for i, m := range shared {
		delete(m, i)
		for to, c := range m {
			d.links[i] = append(d.links[i], link{to, c})
		}
		sort.Slice(d.links[i], func(a, b int) bool { return d.links[i][a].to < d.links[i][b].to })
	}
}

func (d *divider) misfit(size float64) float64 {
	x := size/d.target - 1
	return SizeWeight * x * x
}

// merge joins the smallest zone to the neighbor it is least divided from,
// until there are as many zones as the land has room for.
func (d *divider) merge() {
	n, total := len(d.faces), 0.
	d.size, d.count = make([]float64, n), make([]int, n)
	near := make([]map[int]float64, n)
	for i, f := range d.faces {
		d.zone[i], d.size[i], d.count[i] = i, f.Size, 1
		total += f.Size
		near[i] = map[int]float64{}
		for _, l := range d.links[i] {
			near[i][l.to] = l.cost
		}
	}
	stuck := map[int]bool{}
	for left, want := n, max(1, int(math.Round(total/d.target))); left > want; {
		small := -1
		for z := range d.size {
			if d.count[z] > 0 && !stuck[z] && (small < 0 || d.size[z] < d.size[small]) {
				small = z
			}
		}
		if small < 0 {
			break
		}
		best, gain := -1, math.Inf(-1)
		for z, c := range near[small] {
			// Border removed, less the harm of growing too big.
			g := c/d.scale - d.misfit(max(d.target, d.size[z]+d.size[small]))
			if g > gain || g == gain && z < best {
				best, gain = z, g
			}
		}
		if best < 0 {
			stuck[small] = true
			continue
		}
		for z, c := range near[small] {
			delete(near[z], small)
			if z != best {
				near[z][best] += c
				near[best][z] += c
			}
		}
		for i := range d.zone {
			if d.zone[i] == small {
				d.zone[i] = best
			}
		}
		d.size[best] += d.size[small]
		d.count[best] += d.count[small]
		d.size[small], d.count[small] = 0, 0
		left--
	}
}

// improve moves single faces between zones by simulated annealing: bad moves
// are allowed early on, so it can get out of poor arrangements.
func (d *divider) improve(moves int) {
	random := rand.New(rand.NewSource(1))
	const hot, cold = 0.35, 0.003
	for m := range moves {
		i := random.Intn(len(d.faces))
		if len(d.links[i]) == 0 {
			continue
		}
		from, to := d.zone[i], d.zone[d.links[i][random.Intn(len(d.links[i]))].to]
		if from == to || d.count[from] == 1 {
			continue
		}
		change := 0.
		for _, l := range d.links[i] {
			switch d.zone[l.to] {
			case from:
				change += l.cost
			case to:
				change -= l.cost
			}
		}
		s := d.faces[i].Size
		change = change/d.scale + d.misfit(d.size[from]-s) + d.misfit(d.size[to]+s) - d.misfit(d.size[from]) - d.misfit(d.size[to])
		heat := hot * math.Pow(cold/hot, float64(m)/float64(moves))
		if change > 0 && random.Float64() >= math.Exp(-change/heat) || !d.connectedWithout(i) {
			continue
		}
		d.zone[i] = to
		d.size[from] -= s
		d.size[to] += s
		d.count[from]--
		d.count[to]++
	}
}

// connectedWithout reports whether a face's zone stays in one piece if the
// face leaves it.
func (d *divider) connectedWithout(i int) bool {
	z, start := d.zone[i], -1
	for _, l := range d.links[i] {
		if d.zone[l.to] == z {
			start = l.to
			break
		}
	}
	if start < 0 {
		return false
	}
	seen, stack := map[int]bool{i: true, start: true}, []int{start}
	for len(stack) > 0 {
		f := stack[len(stack)-1]
		stack = stack[:len(stack)-1]
		for _, l := range d.links[f] {
			if d.zone[l.to] == z && !seen[l.to] {
				seen[l.to] = true
				stack = append(stack, l.to)
			}
		}
	}
	return len(seen) == d.count[z]
}

func (d *divider) numbered() []int {
	names := map[int]int{}
	out := make([]int, len(d.zone))
	for i, z := range d.zone {
		if _, ok := names[z]; !ok {
			names[z] = len(names)
		}
		out[i] = names[z]
	}
	return out
}
